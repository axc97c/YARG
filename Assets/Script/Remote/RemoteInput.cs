using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TMPro;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Input;
using YARG.Gameplay;
using YARG.Gameplay.Player;
using YARG.Input;
using YARG.Input.Bindings;
using YARG.Menu.Navigation;
using YARG.Player;

namespace YARG.Remote
{
    /// <summary>
    /// The virtual controller. Unlike a real one, it isn't disabled while the game is in the background.
    /// </summary>
    [InputControlLayout(displayName = "Remote Control", canRunInBackground = true)]
    public class RemoteGamepad : Gamepad
    {
    }

    /// <summary>
    /// Menu, text and gameplay input for the remote control.
    /// </summary>
    public static class RemoteInput
    {
        private static readonly RemoteInputQueue Queue = new();

        private static RemoteGamepad _device;

        // A state event holding what is pressed on the device, changed and sent again for every input
        private static NativeArray<byte> _stateBuffer;
        private static InputEventPtr     _stateEvent;

        private static GameManager _gameManager;
        private static bool        _isInSong;
        private static bool        _releaseControls;

        /// <summary>
        /// The virtual gamepad that <see cref="QueueTimedInput"/> plays on. Connected on first use.
        /// </summary>
        public static InputDevice Device
        {
            get
            {
                if (_device == null)
                {
                    _device = InputSystem.AddDevice<RemoteGamepad>();
                    ResetState();
                }

                return _device;
            }
        }

        public static void Initialize()
        {
            InputSystem.RegisterLayout<RemoteGamepad>();
            InputSystem.onBeforeUpdate += SendDueInputs;
        }

        /// <summary>
        /// Presses a menu button: {action, hold?, press?}. A tap by default, released after "hold" seconds if given.
        /// With "press" as "down" or "up", only does that half.
        /// </summary>
        public static async UniTask<object> PressMenuAction(JObject args)
        {
            if (!Enum.TryParse(args.Value<string>("action"), true, out MenuAction action) ||
                !Enum.IsDefined(typeof(MenuAction), action))
            {
                throw new RemoteRequestException(
                    $"\"action\" must be one of: {string.Join(", ", Enum.GetNames(typeof(MenuAction)))}");
            }

            string press = args.Value<string>("press");
            if (press is not (null or "down" or "up"))
            {
                throw new RemoteRequestException("\"press\" must be \"down\" or \"up\", or left out for a full press.");
            }

            double? hold = args.Value<double?>("hold");
            if (hold < 0)
            {
                throw new RemoteRequestException("\"hold\" is a number of seconds, so it can't be negative.");
            }

            if (press != "up")
            {
                InputManager.OnMenuAction(action, true);
            }

            if (press == null)
            {
                if (hold is { } seconds)
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(seconds), DelayType.Realtime);
                }
                else
                {
                    await UniTask.DelayFrame(2);
                }
            }

            if (press != "down")
            {
                InputManager.OnMenuAction(action, false);
            }

            return new { action = action.ToString() };
        }

        /// <summary>
        /// Types into the focused text field: {text, submit?, clear?}. "clear" empties the field first, and "submit"
        /// presses Enter afterwards. Returns the text of the field, unless it is a password.
        /// </summary>
        public static object EnterText(JObject args)
        {
            var field = RemoteState.FocusedTextField;
            if (field == null)
            {
                throw new RemoteRequestException(
                    "No text field is focused. In the music library, the menu action Search focuses the search field.");
            }

            // Hands the key presses to the field directly, as Unity only delivers them to a focused window
            if (args.Value<bool?>("clear") == true)
            {
                field.ProcessEvent(Event.KeyboardEvent("^a"));
                field.ProcessEvent(Event.KeyboardEvent("backspace"));
            }

            foreach (char character in args.Value<string>("text") ?? string.Empty)
            {
                field.ProcessEvent(new Event { type = EventType.KeyDown, character = character });
            }

            field.ForceLabelUpdate();

            if (args.Value<bool?>("submit") == true)
            {
                field.OnSubmit(null);
                field.DeactivateInputField();
            }

            bool isPassword = field.contentType == TMP_InputField.ContentType.Password;
            return new { text = isPassword ? null : field.text };
        }

        /// <summary>
        /// Queues inputs for the current or loading song: {events: [{time, control, value?}], clear?}. An input at a
        /// note's time hits it dead on. "control" is a path on the virtual gamepad such as "buttonSouth" or
        /// "dpad/down", and a "value" of 0 releases it (default 1). Inputs at the same time keep the order given.
        /// "clear" first drops everything queued and releases all controls. Leaving or restarting the song does too.
        /// Returns the counts for this song, so an empty request just reads them.
        /// </summary>
        /// <remarks>
        /// Bindings put off a release within 5 ms of the press (debounce), so hold controls longer than that.
        /// </remarks>
        public static object QueueTimedInput(JObject args)
        {
            var inputs = new List<RemoteInputEvent>();
            foreach (JObject input in args["events"] ?? new JArray())
            {
                double time = input.Value<double?>("time") ??
                    throw new RemoteRequestException("Every event needs a \"time\" in seconds.");

                string control = input.Value<string>("control");
                if (string.IsNullOrEmpty(control) || Device.TryGetChildControl(control) is not InputControl<float>)
                {
                    var valid = Device.allControls.OfType<InputControl<float>>()
                        .Select(child => child.path[(Device.path.Length + 1)..]);
                    throw new RemoteRequestException(
                        $"Unknown control \"{control}\". Known: {string.Join(", ", valid)}");
                }

                inputs.Add(new RemoteInputEvent(time, control, input.Value<float?>("value") ?? 1f));
            }

            if (inputs.Count > 0 && FindPlayer() == null)
            {
                throw new RemoteRequestException(
                    "No player uses the virtual controller. Set up one that isn't a bot with POST /players first.");
            }

            // Must notice that the last song has ended before adding inputs for the next one
            UpdateIsInSong();
            if (args.Value<bool?>("clear") == true)
            {
                Clear();
            }

            foreach (var input in inputs)
            {
                Queue.Add(input);
            }

            return new { queued = Queue.Queued, sent = Queue.Sent, late = Queue.Late };
        }

        /// <summary>
        /// Lists what to press for the notes of the player on the virtual controller: {player?, from?, to?}, as
        /// {time, length, controls, strum, type}. For five-fret guitar, "controls" are the frets to hold (none for an
        /// open note) when pressing "strum" at the note's time; strumming also hits hammer-ons and taps. For drums,
        /// "controls" are the pads to hit and "strum" is null.
        /// </summary>
        public static object GetNotes(JObject args)
        {
            var gameManager = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            if (gameManager == null || gameManager.Players == null)
            {
                throw new RemoteRequestException("No song has loaded. Start one with POST /song first.");
            }

            int index = args.Value<int?>("player") ?? 0;
            if (index < 0 || index >= gameManager.Players.Count)
            {
                throw new RemoteRequestException($"There is no player {index}, only {gameManager.Players.Count}.");
            }

            var player = gameManager.Players[index];
            var bindings = _device == null
                ? null
                : player.Player.DeviceInfo?.GetSelectedGameplayBindingsForController(_device);
            if (bindings == null)
            {
                throw new RemoteRequestException($"Player {index} doesn't use the virtual controller.");
            }

            var profile = player.Player.Profile;
            switch (player)
            {
                case FiveFretGuitarPlayer guitar when profile.GameMode == GameMode.FiveFretGuitar:
                    return DescribeNotes(guitar.NoteTrack.Notes, args, note => note.Type.ToString(),
                        note => (note.Fret is (int) FiveFretGuitarFret.Open or (int) FiveFretGuitarFret.Wildcard)
                            ? null
                            : GetControl(bindings, (GuitarAction) (note.Fret - (int) FiveFretGuitarFret.Green)),
                        GetControl(bindings, GuitarAction.StrumDown));
                case DrumsPlayer drums when profile.GameMode is GameMode.FourLaneDrums or GameMode.FiveLaneDrums:
                    bool isFiveLane = profile.CurrentInstrument == Instrument.FiveLaneDrums;
                    return DescribeNotes(drums.NoteTrack.Notes, args, note => note.Type.ToString(),
                        note => GetControl(bindings, GetDrumsAction(note.Pad, isFiveLane)), null);
                default:
                    throw new RemoteRequestException(
                        $"Only five-fret guitar and drums can be played remotely, not {profile.GameMode}. Use a bot.");
            }
        }

        private static List<object> DescribeNotes<TNote>(List<TNote> notes, JObject args, Func<TNote, string> getType,
            Func<TNote, string> getControl, string strum)
            where TNote : Note<TNote>
        {
            double start = args.Value<double?>("from") ?? double.MinValue;
            double end = args.Value<double?>("to") ?? double.MaxValue;

            var described = new List<object>();
            foreach (var note in notes)
            {
                if (note.Time < start || note.Time > end)
                {
                    continue;
                }

                double length = 0;
                var controls = new List<string>();
                foreach (var chordNote in note.AllNotes)
                {
                    length = Math.Max(length, chordNote.TimeLength);
                    if (getControl(chordNote) is { } control)
                    {
                        controls.Add(control);
                    }
                }

                described.Add(new { time = note.Time, length, controls, strum, type = getType(note) });
            }

            return described;
        }

        private static DrumsAction GetDrumsAction(int pad, bool isFiveLane)
        {
            // Any pad hits a wildcard note
            if (pad == (int) FourLaneDrumPad.Wildcard)
            {
                return DrumsAction.RedDrum;
            }

            return isFiveLane ? ((FiveLaneDrumPad) pad).ToAction() : ((FourLaneDrumPad) pad).ToAction();
        }

        private static string GetControl(ReusableBindingSet bindings, Enum action)
        {
            var binding = bindings.Bindings.Values.OfType<ReusableButtonBinding>()
                .FirstOrDefault(button => button.Action == Convert.ToInt32(action));
            return binding?.Bindings.FirstOrDefault()?.ControlPath ??
                throw new RemoteRequestException($"The binding set \"{bindings.Name}\" has no button for {action}.");
        }

        private static YargPlayer FindPlayer() =>
            PlayerContainer.Players.FirstOrDefault(player => player.DeviceInfo.ContainsController(_device));

        /// <summary>
        /// Notices when the song scene is left, also by a restart, and drops the inputs meant for it. Goes by the
        /// request to change scenes, since inputs for the next song can arrive while the old scene is still unloading.
        /// </summary>
        private static void UpdateIsInSong()
        {
            bool wasInSong = _isInSong;
            _isInSong = GlobalVariables.Instance.CurrentScene == SceneIndex.Gameplay &&
                !Navigator.Instance.DisableMenuInputs;
            if (wasInSong && !_isInSong)
            {
                Clear();
            }
        }

        private static void Clear()
        {
            Queue.Clear();
            _releaseControls = true;
        }

        /// <summary>
        /// Sends the inputs that came due since the last frame, each stamped with the exact time it was due.
        /// </summary>
        private static void SendDueInputs()
        {
            if (InputManager.IsEditorUpdate)
            {
                return;
            }

            UpdateIsInSong();
            if (_device == null)
            {
                return;
            }

            if (_isInSong && _gameManager == null)
            {
                _gameManager = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            }

            double now = InputState.currentTime;
            var player = FindPlayer();
            if (!_isInSong || player == null || _gameManager == null || !_gameManager.Started || _gameManager.Paused ||
                _gameManager.Rewinding)
            {
                ReleaseControlsIfNeeded(now);
                return;
            }

            // The same conversion as in BasePlayer.OnGameInput
            double calibration = player.Profile.InputCalibrationSeconds;
            double chartNow = _gameManager.GetInputTime(now) - calibration;
            double lastUpdate = _gameManager.InputTime - calibration;
            double songSpeed = _gameManager.SongSpeed;

            // The input system drops events older than the last one, so this can't be later than the inputs below
            ReleaseControlsIfNeeded(RemoteInputQueue.GetTimestamp(lastUpdate, now, chartNow, songSpeed));

            while (Queue.TryTakeDue(now, chartNow, lastUpdate, songSpeed, out var input, out double timestamp))
            {
                var control = (InputControl<float>) _device.TryGetChildControl(input.Control);
                control.WriteValueIntoEvent(input.Value, _stateEvent);
                SendState(timestamp);
            }
        }

        private static void ReleaseControlsIfNeeded(double timestamp)
        {
            if (_releaseControls)
            {
                _releaseControls = false;
                ResetState();
                SendState(timestamp);
            }
        }

        private static void ResetState()
        {
            if (_stateBuffer.IsCreated)
            {
                _stateBuffer.Dispose();
            }

            _stateBuffer = StateEvent.FromDefaultStateFor(_device, out _stateEvent, Allocator.Persistent);
        }

        private static void SendState(double timestamp)
        {
            _stateEvent.time = timestamp;
            InputSystem.QueueEvent(_stateEvent);
        }
    }
}
