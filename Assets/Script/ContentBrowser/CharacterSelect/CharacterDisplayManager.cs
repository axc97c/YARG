using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UniVRM10;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Settings;
using YARG.Settings.Customization;
using YARG.Venue.Characters;

namespace YARG.ContentBrowser.CharacterSelect
{
    public class CharacterDisplayManager : MonoBehaviour
    {
        [SerializeField]
        private GameObject _displayPrefab;
        [SerializeField]
        private CharacterSelectPopupMenu _assignPopup;
        [SerializeField]
        private TextMeshPro _characterName;
        [SerializeField]
        private TextMeshPro _characterCredits;

        [Header("Lights")]
        [SerializeField]
        private Light _spotlight;
        [SerializeField]
        private Light _leftLight;
        [SerializeField]
        private Light _rightLight;

        [Header("Locations")]
        [SerializeField]
        private Transform _selectedLocation;
        [SerializeField]
        private Transform _leftLocation;
        [SerializeField]
        private Transform _rightLocation;
        [SerializeField]
        private Transform _hiddenLocation;

        // We will have up to 3 characters displayed at once, plus one hidden
        private readonly Podium[] _podiums = new Podium[4];

        private GameObject _instance;

        private const float SPOTLIGHT_INTENSITY = 15.0f;

        // How far from the front characters are kept loaded. The podiums show up to 2 away while they turn.
        private const int LOAD_DISTANCE = 2;

        public class CharacterInfo
        {
            /// <summary>Null unless the character is loaded, which only those near the front are.</summary>
            public GameObject Prefab;
            public string     Name;
            public string     Author;
            /// <summary>The game the character is from, which is its description. Empty if there is none.</summary>
            public string     Game = string.Empty;
            public string     Identifier;
            public bool       IsAddressable;
            public bool       IsBroken;
            public AsyncOperationHandle<GameObject> Handle;
            public readonly List<AssetBundle> Bundles = new();

            public string Credits => string.Join(" - ", new[] { Game, Author }.Where(s => !string.IsNullOrEmpty(s)));
        }

        // By game, then by name
        private readonly List<CharacterInfo> _characters = new();
        private int _currentCharacterIndex = 0;

        private bool _isLoading = false;

        // The character currently at the front of the carousel
        private CharacterInfo _primaryCharacter;

        // The currently selected character
        private CharacterInfo _selectedCharacter;

        // The band slot that Select/Unselect/IsSelected operate on
        private static VenueCharacter.CharacterType _selectedSlot = VenueCharacter.CharacterType.Vocals;
        private static readonly VenueCharacter.CharacterType[] SlotOrder =
        {
            VenueCharacter.CharacterType.Vocals,
            VenueCharacter.CharacterType.Guitar,
            VenueCharacter.CharacterType.Bass,
            VenueCharacter.CharacterType.Drums,
            VenueCharacter.CharacterType.Keys,
        };

        public static VenueCharacter.CharacterType SelectedSlot => _selectedSlot;

        // Rotation stuffs
        private const float MOVE_DURATION = 0.4f;
        private       float _currentAngle = 0f;
        private       Tween _rotationTween;

        // Start is called once before the first execution of Update after the MonoBehaviour is created
        private async UniTaskVoid Start()
        {
            // Clear text until we have a character
            _characterName.text = string.Empty;
            _characterCredits.text = string.Empty;

            var loading = new LoadingContext();
            loading.SetLoadingText("Loading characters...");

            try
            {
                await ListCharacters(this.GetCancellationTokenOnDestroy());
            }
            finally
            {
                loading.Dispose();
            }

            // Replaced with the full scheme once there is a character in front
            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Exit),
            }, true));

            if (_characters.Count == 0)
            {
                _characterName.SetText(Localize.Key("Menu.Content.CharacterSelect.NoCharacters"));
                _characterCredits.SetText(Localize.Key("Menu.Content.CharacterSelect.NoCharactersSubtext"));
            }

            // Instantiate all CharacterDisplays first, then assign them front-first so that the
            // layout matches the rotation direction (Left = +1, Right = -1):
            // index 0 (Left)  = _currentCharacterIndex + 1 (wrapping if necessary)
            // index 1 (Front) = _currentCharacterIndex
            // index 2 (Right) = _currentCharacterIndex - 1 (wrapping if necessary)
            // index 3 (Hidden) is left empty and is only populated while rotating
            for (int i = 0; i < _podiums.Length; i++)
            {
                var instance = Instantiate(_displayPrefab, GetDisplayLocation(i));
                _podiums[i] = instance.GetComponent<Podium>();
            }

            _podiums[3].gameObject.SetActive(false);

            ShowCurrentCharacters();
        }

        /// <summary>
        /// Puts the current character and its neighbours on the podiums, without turning them.
        /// </summary>
        private void ShowCurrentCharacters()
        {
            var assignedCharacters = new HashSet<CharacterInfo>();
            _podiums[1].SetCharacter(GetUniqueCharacterInfo(0, assignedCharacters));
            _podiums[0].SetCharacter(GetUniqueCharacterInfo(1, assignedCharacters));
            _podiums[2].SetCharacter(GetUniqueCharacterInfo(-1, assignedCharacters));

            UpdatePrimaryCharacter();
            UpdateLoadedCharacters();
        }

        private void UpdateNavigationScheme()
        {
            if (_characters.Count == 0 || _spotlight == null || _podiums[1] == null)
            {
                return;
            }

            Navigator.Instance.PopScheme();

            var assignEntry = new NavigationScheme.Entry(MenuAction.Green,
                "Menu.Content.CharacterSelect.Assign", OpenAssignPopup);
            var unhideEntry = new NavigationScheme.Entry(MenuAction.Orange, "Menu.Content.CharacterSelect.Unhide", Unhide);
            var hideEntry = new NavigationScheme.Entry(MenuAction.Orange, "Menu.Content.CharacterSelect.Hide", Hide);
            var unsetEntry = new NavigationScheme.Entry(MenuAction.Orange, "Menu.Content.CharacterSelect.Unset", OpenUnsetPopup);

            var navigationEntries = new List<NavigationScheme.Entry>
            {
                new (MenuAction.Red, "Menu.Common.Back", Exit),
                new (MenuAction.Left, "Menu.Content.CharacterSelect.Scroll", Left),
                new (MenuAction.Right, "Menu.Content.CharacterSelect.Scroll", Right),
                new (MenuAction.Up, "Menu.Common.Up", () => JumpLetter(-1)),
                new (MenuAction.Down, "Menu.Common.Down", () => JumpLetter(1)),
                new (MenuAction.Yellow, "Menu.Content.CharacterSelect.PreviousGame", () => JumpGame(-1)),
                new (MenuAction.Blue, "Menu.Content.CharacterSelect.NextGame", () => JumpGame(1)),
            };

            if (_primaryCharacter != null && _assignPopup != null)
            {
                // TODO: When we have compatibility requirements, re-enable this guard together with the filter in CharacterSelectPopupMenu.
                // if (CanSelectForSlot(_primaryCharacter, _selectedSlot))
                navigationEntries.Insert(0, assignEntry);

                // Secondary action goes right after Back
                const int secondaryIndex = 2;

                if (IsSelected(_primaryCharacter))
                {
                    navigationEntries.Insert(secondaryIndex, unsetEntry);
                }
                else if (IsHidden(_primaryCharacter))
                {
                    navigationEntries.Insert(secondaryIndex, unhideEntry);
                }
                else
                {
                    navigationEntries.Insert(secondaryIndex, hideEntry);
                }
            }

            _ = Navigator.Instance.PushScheme(new NavigationScheme(navigationEntries, true));
        }

        private Transform GetDisplayLocation(int index)
        {
            return index switch
            {
                0 => _leftLocation,
                1 => _selectedLocation,
                2 => _rightLocation,
                3 => _hiddenLocation,
                _ => throw new ArgumentOutOfRangeException(nameof(index), index, null)
            };
        }

        private CharacterInfo GetUniqueCharacterInfo(int offset, HashSet<CharacterInfo> assigned)
        {
            var characterInfo = GetCharacterInfo(offset);
            if (characterInfo == null || !assigned.Add(characterInfo))
            {
                return null;
            }

            return characterInfo;
        }

        private CharacterInfo GetCharacterInfo(int offset)
        {
            if (_characters.Count == 0)
            {
                return null;
            }

            return _characters[WrapCharacterIndex(_currentCharacterIndex + offset)];
        }

        private int WrapCharacterIndex(int index)
        {
            int count = _characters.Count;
            if (count == 0)
            {
                return 0;
            }

            return ((index % count) + count) % count;
        }

        private void UpdatePrimaryCharacter()
        {
            if (_characters.Count == 0)
            {
                return;
            }

            var selectedPodium = _podiums[1];

            if (selectedPodium == null || selectedPodium.CharacterInfo == null)
            {
                // An empty podium is in front, so nothing can be confirmed/hidden/unselected
                _primaryCharacter = null;
                _characterName.SetText(string.Empty);
                _characterCredits.SetText(string.Empty);
                _spotlight.color = GetSelectionLightColor(null);

                UpdateNavigationScheme();
                return;
            }

            _primaryCharacter = selectedPodium.CharacterInfo;
            _characterName.SetText(selectedPodium.Name);
            _characterCredits.SetText(selectedPodium.Credits);

            _spotlight.color = GetSelectionLightColor(_primaryCharacter);

            UpdateNavigationScheme();
        }

        /// <summary>
        /// Changes which band slot the character select screen assigns characters to.
        /// </summary>
        public void SetSelectedSlot(VenueCharacter.CharacterType slot)
        {
            if (_selectedSlot == slot)
            {
                return;
            }

            _selectedSlot = slot;
            RefreshSelectionLights();
            UpdateNavigationScheme();
        }

        /// <summary>
        /// Cycles to the next (or previous) band slot.
        /// </summary>
        public void CycleSelectedSlot(bool forward = true)
        {
            var index = Array.IndexOf(SlotOrder, _selectedSlot);
            if (index < 0)
            {
                index = 0;
            }

            index = (index + (forward ? 1 : SlotOrder.Length - 1)) % SlotOrder.Length;
            SetSelectedSlot(SlotOrder[index]);
        }

        private void RefreshSelectionLights()
        {
            if (_characters.Count == 0 || _spotlight == null || _podiums[1] == null)
            {
                return;
            }

            foreach (var podium in _podiums)
            {
                if (podium == null || podium.CharacterInfo == null)
                {
                    continue;
                }

                podium.SetLightColor(GetSelectionLightColor(podium.CharacterInfo), 0f);
            }

            _spotlight.color = GetSelectionLightColor(_primaryCharacter);
        }

        /// <summary>
        /// Role-agnostic characters can fill any slot, but characters with bespoke animations only fit their baked type.
        /// </summary>
        public static bool CanSelectForSlot(CharacterInfo characterInfo, VenueCharacter.CharacterType slot)
        {
            if (characterInfo == null)
            {
                return false;
            }

            if (characterInfo.Prefab == null)
            {
                return true;
            }

            var venueCharacter = characterInfo.Prefab.GetComponent<VenueCharacter>();
            if (venueCharacter is VRMCharacter { UseCustomAnimations: true })
            {
                return venueCharacter.Type == slot;
            }

            return true;
        }

        public CharacterInfo PrimaryCharacter => _primaryCharacter;

        public static bool IsSlotOccupied(VenueCharacter.CharacterType slot)
        {
            return IsGlobalSlotOccupied(slot)
                || ProfileCustomization.GetCharacterForSlot(slot) != null;
        }

        public static bool IsGlobalSlotOccupied(VenueCharacter.CharacterType slot)
        {
            return SettingsManager.Settings.CustomCharacters.ContainsKey(slot);
        }

        public static bool IsAssignedToAnyPlayer(CharacterInfo characterInfo)
        {
            return GetPlayersWithCharacter(characterInfo).Count > 0;
        }

        /// <summary>
        /// The connected players that currently have the given character assigned.
        /// </summary>
        public static List<YargPlayer> GetPlayersWithCharacter(CharacterInfo characterInfo)
        {
            var players = new List<YargPlayer>();
            if (characterInfo == null)
            {
                return players;
            }

            foreach (var player in ProfileCustomization.GetAssignablePlayers())
            {
                if (ProfileCustomization.GetCharacter(player.Profile) is { } playerInfo &&
                    playerInfo.Identifier == characterInfo.Identifier)
                {
                    players.Add(player);
                }
            }

            return players;
        }

        /// <summary>
        /// Re-pushes the character select navigation scheme after a popup consumed it.
        /// </summary>
        public void RefreshNavigationSchemeAfterPopup()
        {
            UpdateNavigationScheme();
        }

        private void OpenAssignPopup()
        {
            if (_primaryCharacter == null || _assignPopup == null)
            {
                return;
            }

            _assignPopup.OpenAssign();
        }

        /// <summary>
        /// Assigns the character currently on the front podium to the given band slot.
        /// </summary>
        public void AssignToSlot(VenueCharacter.CharacterType slot)
        {
            if (_primaryCharacter == null)
            {
                return;
            }

            // Slot compatibility is intentionally not enforced while non-native assignments
            // are being tested. Re-enable this together with the popup's filter.
            //
            // if (!CanSelectForSlot(_primaryCharacter, slot))
            // {
            //     YargLogger.LogFormatWarning("Character {0} cannot be assigned to the {1} slot",
            //         _primaryCharacter.Name, slot);
            //     return;
            // }

            _selectedSlot = slot;

            var characterInfo = GetPrimaryCharacterInfo();

            if (SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Remove(characterInfo);
            }

            SettingsManager.Settings.CustomCharacters[slot] = characterInfo;

            FlashAssigned();

            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Content.CharacterSelect.AssignedToSlot",
                slot.ToLocalizedName()));
        }

        /// <summary>
        /// Assigns the character currently on the front podium to a connected player's profile.
        /// </summary>
        public void AssignToPlayer(YargPlayer player)
        {
            if (_primaryCharacter == null || player == null)
            {
                return;
            }

            var characterInfo = GetPrimaryCharacterInfo();

            if (SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Remove(characterInfo);
            }

            ProfileCustomization.SetCharacter(player.Profile, characterInfo);

            FlashAssigned();

            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Content.CharacterSelect.AssignedToPlayer",
                player.Profile.Name));
        }

        private CustomCharacterInfo GetPrimaryCharacterInfo()
        {
            return new CustomCharacterInfo
            {
                Source = _primaryCharacter.IsAddressable
                    ? CustomCharacterSource.Addressable
                    : CustomCharacterSource.File,
                Identifier = _primaryCharacter.Identifier,
            };
        }

        // Turn the spotlight gold or something
        private void FlashAssigned()
        {
            _spotlight.DOColor(Color.gold, MOVE_DURATION * 0.333f);
            _podiums[1].SetLightColor(Color.gold, MOVE_DURATION * 0.333f);

            for (var i = 0; i < _podiums.Length; i++)
            {
                var podium = _podiums[i];
                if (i != 1 && podium.Light.color == Color.gold)
                {
                    podium.SetLightColor(Color.white, MOVE_DURATION * 0.333f);
                }
            }
        }

        /// <summary>
        /// Clears the given band slot's character.
        /// </summary>
        public void UnsetGlobal(VenueCharacter.CharacterType slot)
        {
            SettingsManager.Settings.CustomCharacters.Remove(slot);

            RefreshSelectionLights();

            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Content.CharacterSelect.UnsetGlobal",
                slot.ToLocalizedName()));
        }

        /// <summary>
        /// Clears a connected player's custom character.
        /// </summary>
        public void UnsetPlayer(YargPlayer player)
        {
            if (player == null)
            {
                return;
            }

            ProfileCustomization.SetCharacter(player.Profile, null);

            RefreshSelectionLights();

            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Content.CharacterSelect.UnsetPlayer",
                player.Profile.Name));
        }

        private void OpenUnsetPopup()
        {
            if (_assignPopup == null)
            {
                return;
            }

            if (!IsSelected(_primaryCharacter))
            {
                ToastManager.ToastInformation(Localize.Key("Menu.Content.CharacterSelect.NothingToUnset"));
                return;
            }

            _assignPopup.OpenUnset();
        }

        private void Hide()
        {
            if (_primaryCharacter == null)
            {
                return;
            }

            var characterInfo = new CustomCharacterInfo
            {
                Source = _primaryCharacter.IsAddressable
                    ? CustomCharacterSource.Addressable
                    : CustomCharacterSource.File,
                Identifier = _primaryCharacter.Identifier,
            };

            if (!SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Add(characterInfo);
            }

            _spotlight.DOColor(Color.darkRed, MOVE_DURATION * 0.333f);
            _podiums[1].SetLightColor(Color.darkRed, MOVE_DURATION * 0.333f);

            UpdateNavigationScheme();
        }

        private void Unhide()
        {
            if (_primaryCharacter == null)
            {
                return;
            }

            var characterInfo = new CustomCharacterInfo
            {
                Source = _primaryCharacter.IsAddressable
                    ? CustomCharacterSource.Addressable
                    : CustomCharacterSource.File,
                Identifier = _primaryCharacter.Identifier,
            };

            if (SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
            {
                SettingsManager.Settings.HiddenCharacters.Remove(characterInfo);
            }

            _spotlight.DOColor(Color.white, MOVE_DURATION * 0.333f);
            _podiums[1].SetLightColor(Color.white, MOVE_DURATION * 0.333f);

            UpdateNavigationScheme();
        }

        private void Right()
        {
            RotateStep(false);
        }

        private void Left()
        {
            RotateStep(true);
        }

        private void JumpLetter(int step)
        {
            // The same letter in the next game is another section
            Jump(step, character => character.Game + "\n" + character.Name.Substring(0, 1).ToUpperInvariant());
        }

        private void JumpGame(int step)
        {
            Jump(step, character => character.Game);
        }

        private void Jump(int step, Func<CharacterInfo, string> section)
        {
            _rotationTween?.Complete();
            _currentCharacterIndex = FindSection(_characters.Select(section).ToList(), _currentCharacterIndex, step);
            ShowCurrentCharacters();
        }

        /// <summary>
        /// The start of the next section, or for a negative <paramref name="step"/> the closest start before
        /// <paramref name="index"/>. Goes round at the ends.
        /// </summary>
        /// <param name="sections">The section of each item. Those of one section are next to each other.</param>
        public static int FindSection(List<string> sections, int index, int step)
        {
            var starts = Enumerable.Range(0, sections.Count).Where(i => i == 0 || sections[i] != sections[i - 1]).ToList();
            int found = step > 0 ? starts.FindIndex(start => start > index) : starts.FindLastIndex(start => start < index);
            return found >= 0 ? starts[found] : starts[step > 0 ? 0 : ^1];
        }

        private void RotateStep(bool clockwise)
        {
            if (_characters.Count < 2 || (_rotationTween != null && _rotationTween.IsPlaying()))
            {
                return;
            }

            var step = clockwise ? 1 : -1;
            var hidden = _podiums[3];

            // Activate before assigning the character, otherwise the Animator trigger is dropped
            hidden.gameObject.SetActive(true);
            hidden.SetCharacter(GetCharacterInfo(step * 2));

            _currentCharacterIndex = WrapCharacterIndex(_currentCharacterIndex + step);
            LoadNearbyCharacters().Forget();

            Rotate(clockwise, _podiums[clockwise ? 0 : 2].CharacterInfo, () =>
            {
                OnRotateComplete(clockwise);
            });
        }

        private void OnRotateComplete(bool clockwise)
        {
            var rotated = new Podium[_podiums.Length];

            for (var i = 0; i < _podiums.Length; i++)
            {
                var newIndex = clockwise
                    ? WrapPodiumIndex(i + 1)
                    : WrapPodiumIndex(i - 1);

                rotated[newIndex] = _podiums[i];
            }

            for (var i = 0; i < _podiums.Length; i++)
            {
                _podiums[i] = rotated[i];
            }

            _podiums[3].ClearCharacter();
            _podiums[3].gameObject.SetActive(false);

            _currentAngle = 0f;
            UpdatePodiumPositions(_currentAngle);
            UpdatePrimaryCharacter();
            UpdateLoadedCharacters();
        }

        private int WrapPodiumIndex(int index)
        {
            return (index + _podiums.Length) % _podiums.Length;
        }

        private void Exit()
        {
            // Pop navigation scheme and go back to the menu scene
            Navigator.Instance.PopScheme();
            GlobalVariables.Instance.LoadScene(SceneIndex.Menu);
        }

        /// <summary>
        /// Fills the list with the details of every character, without loading any.
        /// </summary>
        private async UniTask ListCharacters(CancellationToken ct)
        {
            var folder = Path.Combine(CustomContentManager.CustomizationDirectory, "characters");
            var files = await UniTask.RunOnThreadPool(() =>
            {
                var read = new List<(string File, CharacterPackageMetadata Metadata)>();
                if (!Directory.Exists(folder))
                {
                    return read;
                }

                foreach (string file in Directory.GetFiles(folder, "*.yargchar"))
                {
                    if (CharacterPackage.TryReadMetadata(file, out var metadata, out string error))
                    {
                        read.Add((file, metadata));
                    }
                    else
                    {
                        YargLogger.LogError(error);
                    }
                }

                return read;
            }, cancellationToken: ct);

            _characters.AddRange(files
                .Select(entry => new CharacterInfo
                {
                    Identifier = entry.File,
                    Name = entry.Metadata.Name,
                    Author = string.IsNullOrEmpty(entry.Metadata.Author)
                        ? Localize.Key("Menu.Content.CharacterSelect.UnspecifiedAuthor")
                        : entry.Metadata.Author,
                    Game = entry.Metadata.Description,
                })
                .OrderBy(character => character.Game.Length == 0) // those without a game last
                .ThenBy(character => character.Game, StringComparer.OrdinalIgnoreCase)
                .ThenBy(character => character.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(character => character.Identifier, StringComparer.OrdinalIgnoreCase));

            // Ask addressables if there are any remote characters
            var locationsHandle = Addressables.LoadResourceLocationsAsync("character");
            try
            {
                await locationsHandle.Task;
                ct.ThrowIfCancellationRequested();

                if (locationsHandle.Status == AsyncOperationStatus.Succeeded && locationsHandle.Result != null)
                {
                    // The name is a fallback until the character is loaded
                    _characters.AddRange(locationsHandle.Result
                        .Select(location => location.PrimaryKey)
                        .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
                        .Select(key => new CharacterInfo
                        {
                            Identifier = key,
                            Name = key[(key.LastIndexOf('/') + 1)..],
                            IsAddressable = true,
                        }));
                }
            }
            finally
            {
                if (locationsHandle.IsValid())
                {
                    Addressables.Release(locationsHandle);
                }
            }
        }

        /// <summary>
        /// Loads the characters near the front, and frees the others.
        /// </summary>
        private void UpdateLoadedCharacters()
        {
            var near = NearbyCharacters().ToHashSet();
            foreach (var character in _characters)
            {
                if (!near.Contains(character))
                {
                    Unload(character);
                }
            }

            LoadNearbyCharacters().Forget();
        }

        /// <summary>
        /// The characters to have loaded, the front one first.
        /// </summary>
        private IEnumerable<CharacterInfo> NearbyCharacters()
        {
            for (int distance = 0; distance <= LOAD_DISTANCE && _characters.Count > 0; distance++)
            {
                yield return GetCharacterInfo(distance);
                yield return GetCharacterInfo(-distance);
            }
        }

        private async UniTaskVoid LoadNearbyCharacters()
        {
            if (_isLoading)
            {
                return;
            }

            _isLoading = true;
            var ct = this.GetCancellationTokenOnDestroy();

            // One at a time and looked up each time, so that jumping on doesn't leave a queue of characters to load
            while (NearbyCharacters().FirstOrDefault(c => c.Prefab == null && !c.IsBroken) is { } character)
            {
                try
                {
                    await (character.IsAddressable ? LoadRemoteCharacter(character) : LoadLocalCharacter(character, ct));
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    YargLogger.LogException(e, $"Error loading character {character.Identifier}");
                }

                if (ct.IsCancellationRequested)
                {
                    Unload(character);
                    return;
                }

                if (character.Prefab == null)
                {
                    character.IsBroken = true;
                    Unload(character);
                }
                else if (!NearbyCharacters().Contains(character))
                {
                    Unload(character);
                }

                foreach (var podium in _podiums)
                {
                    if (character.Prefab != null && podium.CharacterInfo == character)
                    {
                        podium.SetCharacter(character);
                    }
                }

                if (_primaryCharacter == character)
                {
                    UpdatePrimaryCharacter();
                }
            }

            _isLoading = false;
        }

        private static async UniTask LoadLocalCharacter(CharacterInfo character, CancellationToken ct)
        {
            var result = await CharacterPrefabLoader.LoadAsync(character.Identifier, ct, character.Bundles);
            if (result.Prefab == null)
            {
                YargLogger.LogError(result.Error);
                return;
            }

            // A bare bundle from before .yargchar carried metadata only has the model's own credit
            if (result.Metadata.IsLegacy)
            {
                ReadModelCredits(character, result.Prefab);
            }

            character.Prefab = result.Prefab;
        }

        private static async UniTask LoadRemoteCharacter(CharacterInfo character)
        {
            character.Handle = Addressables.LoadAssetAsync<GameObject>(character.Identifier);
            var prefab = await character.Handle.Task;
            if (prefab != null)
            {
                ReadModelCredits(character, prefab);
                character.Prefab = prefab;
            }
        }

        private static void ReadModelCredits(CharacterInfo character, GameObject prefab)
        {
            var vrmInstance = prefab.GetComponent<Vrm10Instance>();
            var meta = vrmInstance != null && vrmInstance.Vrm != null ? vrmInstance.Vrm.Meta : null;
            if (meta == null)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(meta.Name))
            {
                character.Name = meta.Name;
            }

            if (meta.Authors is { Count: > 0 } authors)
            {
                character.Author = string.Join(", ", authors);
            }
        }

        private static void Unload(CharacterInfo character)
        {
            if (character.Handle.IsValid())
            {
                Addressables.Release(character.Handle);
            }

            foreach (var bundle in character.Bundles)
            {
                bundle.Unload(true);
            }

            character.Bundles.Clear();
            character.Prefab = null;
        }

        private void Rotate(bool clockwise, CharacterInfo nextPrimary, Action onRotationComplete)
        {
            if (_rotationTween != null && _rotationTween.IsPlaying())
            {
                _rotationTween.Complete();
            }

            var textHidden = false;
            var textUpdated = false;

            float target = _currentAngle + (clockwise ? 90f : -90f);

            _rotationTween = DOTween.To(() => _currentAngle, x => _currentAngle = x, target, MOVE_DURATION)
                .SetEase(Ease.InOutCubic)
                .OnUpdate(() =>
                {
                    UpdatePodiumPositions(_currentAngle);

                    var progress = _rotationTween.ElapsedPercentage();
                    if (_characters.Count > 0)
                    {
                        if (!textHidden && progress > 0.2f)
                        {
                            _characterName.SetText(string.Empty);
                            _characterCredits.SetText(string.Empty);
                            _spotlight.DOIntensity(0f, MOVE_DURATION * 0.333f)
                                .OnComplete(() => _spotlight.color = Color.white);
                            textHidden = true;
                        }

                        if (!textUpdated && progress > 0.8f)
                        {
                            if (nextPrimary != null)
                            {
                                _characterName.SetText(nextPrimary.Name);
                                _characterCredits.SetText(nextPrimary.Credits);
                                _spotlight.color = GetSelectionLightColor(nextPrimary);
                                _spotlight.DOIntensity(SPOTLIGHT_INTENSITY, MOVE_DURATION * 0.333f);
                            }

                            textUpdated = true;
                        }
                    }
                })
                .OnComplete(() =>
                {
                    onRotationComplete?.Invoke();
                    _rotationTween = null;
                });
        }

        private void UpdatePodiumPositions(float angle)
        {
            var radius = Mathf.Abs(_leftLocation.position.x);
            for (int i = 0; i < _podiums.Length; i++)
            {
                if (_podiums[i] == null)
                {
                    continue;
                }

                var baseAngle = i * (360f / _podiums.Length);
                var totalRadians = (baseAngle + angle) * Mathf.Deg2Rad;

                var x = Mathf.Cos(totalRadians) * radius;
                var z = (Mathf.Sin(totalRadians) * radius) - radius;

                _podiums[i].transform.position = new Vector3(x, _podiums[i].transform.position.y, z);
            }
        }

        /// <summary>
        /// Whether the given character is assigned to the given band slot.
        /// </summary>
        public static bool IsAssignedToSlot(CharacterInfo characterInfo, VenueCharacter.CharacterType slot)
        {
            return characterInfo != null
                && SettingsManager.Settings.CustomCharacters.TryGetValue(slot, out var slotInfo)
                && slotInfo.Identifier == characterInfo.Identifier;
        }

        /// <summary>
        /// Whether the given character is assigned to any band slot.
        /// </summary>
        public static bool IsAssignedToAnySlot(CharacterInfo characterInfo)
        {
            if (characterInfo == null)
            {
                return false;
            }

            foreach (var slotInfo in SettingsManager.Settings.CustomCharacters.Values)
            {
                if (slotInfo.Identifier == characterInfo.Identifier)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether the given character is assigned to a band slot or a player.
        /// </summary>
        public static bool IsSelected(CharacterInfo characterInfo)
        {
            return IsAssignedToAnySlot(characterInfo) || IsAssignedToAnyPlayer(characterInfo);
        }

        public static Color GetSelectionLightColor(CharacterInfo characterInfo)
        {
            if (characterInfo == null)
            {
                return Color.white;
            }

            if (IsSelected(characterInfo))
            {
                return Color.gold;
            }

            return IsHidden(characterInfo) ? Color.darkRed : Color.white;
        }

        public static bool IsHidden(CharacterInfo characterInfo)
        {
            var customInfo = new CustomCharacterInfo
            {
                Source = characterInfo.IsAddressable ? CustomCharacterSource.Addressable : CustomCharacterSource.File,
                Identifier = characterInfo.Identifier
            };

            return SettingsManager.Settings.HiddenCharacters.Contains(customInfo);
        }

        private void OnDestroy()
        {
            _rotationTween?.Kill();

            foreach (var podium in _podiums)
            {
                if (podium != null)
                {
                    Destroy(podium.gameObject);
                }
            }

            foreach (var character in _characters)
            {
                Unload(character);
            }

            Resources.UnloadUnusedAssets();
        }
    }
}
