using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UniGLTF;
using UniHumanoid;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Venue.Characters;
using YARG.Venue.Instruments;

namespace YARG.Editor
{
    /// <summary>
    /// Turns characters, guitars and basses extracted from the Guitar Hero and Rock Band games into .yargchar and
    /// .yarginst packages, see docs/converted-characters.md. The imported assets are kept out of the repo.
    /// </summary>
    public static class GuitarHeroModelImporter
    {
        private const string FOLDER = "Assets/Authoring/Characters/GuitarHero";
        private const string CUTOUT_MATERIAL = "Assets/Authoring/Characters/Ethan/Materials/hair.mat";
        private const string BAND_MATERIAL = "Assets/Authoring/Venue/Festival/Materials/CSDrummer.mat";
        private const string SAMPLE_CHARACTER = "Assets/Authoring/Characters/Ethan/EthanBass.prefab";

        // The names in Neversoft's games, then in Harmonix's and Lego Rock Band. {0} is L or R, {1} Left or Right.
        // Jaw and eyes are left out, so they keep their rest pose.
        private static readonly (HumanBodyBones Left, HumanBodyBones Right, string Name)[] SIDE_BONES =
        {
            (HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder, "Bone_Collar_{0}|bone_{0}-clavicle|{1}Shoulder"),
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, "bone_bicep_{0}|bone_{0}-upperArm|{1}Arm"),
            (HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, "bone_forearm_{0}|bone_{0}-foreArm|{1}ForeArm"),
            (HumanBodyBones.LeftHand, HumanBodyBones.RightHand, "bone_palm_{0}|bone_{0}-hand|bone_{0} Hand|{1}Hand"),
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg, "bone_thigh_{0}|bone_{0}-thigh|{1}UpLeg"),
            (HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, "bone_knee_{0}|bone_{0}-knee|{1}Knee"),
            (HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, "bone_ankle_{0}|bone_{0}-ankle|bone_{0}-foot|{1}Foot"),
            (HumanBodyBones.LeftToes, HumanBodyBones.RightToes, "Bone_Toe_{0}|bone_{0}-toe|{1}ToeBase"),
            (HumanBodyBones.LeftThumbProximal, HumanBodyBones.RightThumbProximal, "Bone_Hand_Thumb_Base_{0}|bone_{0}-thumb01"),
            (HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.RightThumbIntermediate, "Bone_Hand_Thumb_Mid_{0}|bone_{0}-thumb02"),
            (HumanBodyBones.LeftThumbDistal, HumanBodyBones.RightThumbDistal, "Bone_Hand_Thumb_Top_{0}|bone_{0}-thumb03"),
            (HumanBodyBones.LeftIndexProximal, HumanBodyBones.RightIndexProximal, "Bone_Hand_Index_Base_{0}|bone_{0}-index01"),
            (HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.RightIndexIntermediate, "Bone_Hand_Index_Mid_{0}|bone_{0}-index02"),
            (HumanBodyBones.LeftIndexDistal, HumanBodyBones.RightIndexDistal, "Bone_Hand_Index_Top_{0}|bone_{0}-index03"),
            (HumanBodyBones.LeftMiddleProximal, HumanBodyBones.RightMiddleProximal, "Bone_Hand_Middle_Base_{0}|bone_{0}-middlefinger01"),
            (HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.RightMiddleIntermediate, "Bone_Hand_Middle_Mid_{0}|bone_{0}-middlefinger02"),
            (HumanBodyBones.LeftMiddleDistal, HumanBodyBones.RightMiddleDistal, "Bone_Hand_Middle_Top_{0}|bone_{0}-middlefinger03"),
            (HumanBodyBones.LeftRingProximal, HumanBodyBones.RightRingProximal, "Bone_Hand_Ring_Base_{0}|bone_{0}-ringfinger01"),
            (HumanBodyBones.LeftRingIntermediate, HumanBodyBones.RightRingIntermediate, "Bone_Hand_Ring_Mid_{0}|bone_{0}-ringfinger02"),
            (HumanBodyBones.LeftRingDistal, HumanBodyBones.RightRingDistal, "Bone_Hand_Ring_Top_{0}|bone_{0}-ringfinger03"),
            (HumanBodyBones.LeftLittleProximal, HumanBodyBones.RightLittleProximal, "Bone_Hand_Pinkey_Base_{0}|bone_{0}-pinky01"),
            (HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.RightLittleIntermediate, "Bone_Hand_Pinkey_Mid_{0}|bone_{0}-pinky02"),
            (HumanBodyBones.LeftLittleDistal, HumanBodyBones.RightLittleDistal, "Bone_Hand_Pinkey_Top_{0}|bone_{0}-pinky03"),
        };

        // Things that some band members of Guitar Hero 1 and 2 have in their hands or sit on; the game has its own
        private static readonly string[] PROPS = { "mic", "obj_mic_stand", "bass", "keyboard", "seat", "metal" };

        private static readonly (HumanBodyBones Bone, string Name)[] MIDDLE_BONES =
        {
            (HumanBodyBones.Hips, "bone_pelvis|Hips"),
            (HumanBodyBones.Spine, "bone_stomach_lower|bone_spine|bone_spine1|Spine"),
            (HumanBodyBones.Chest, "Bone_Stomach_Upper|bone_spine2|bone_spine1|Spine1"),
            (HumanBodyBones.UpperChest, "bone_chest|bone_spine3"),
            (HumanBodyBones.Neck, "bone_neck|Neck"),
            (HumanBodyBones.Head, "bone_head|Head"),
        };

        /// <summary>
        /// Batch entry. Args: -models list.txt -modelsOut folder. Each line of the list: path of the .glb; name to show;
        /// Male, Female, Guitar or Bass; game. For a character optionally also: band, as the start of its venues' names;
        /// roles, its role in the band first; own instruments, which come earlier in the list. Example of these:
        /// GHM; Guitar; Guitar=GHM_kirk_guitar.yarginst
        /// The packages go to the folders characters and instruments in the output folder, and a picture of each character to
        /// characters/shots.
        /// </summary>
        public static void Run()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name) => args[Array.IndexOf(args, name) + 1];
            int failed = 0;
            BackgroundHelper.ExportMacShaders = false; // they share one file, see BuildMacShaders
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); // for the pictures
            foreach (string line in File.ReadAllLines(Arg("-models")).Where(l => l.Trim().Length > 0))
            {
                var fields = line.Split(';').Select(f => f.Trim()).ToArray();
                try
                {
                    string file = Import(fields, Arg("-modelsOut"));
                    Debug.Log($"[GuitarHeroModel] {file}: {new FileInfo(file).Length / 1024} KB");
                }
                catch (Exception e)
                {
                    failed++;
                    Debug.LogError($"[GuitarHeroModel] {line}: {e}");
                }
            }

            EditorApplication.Exit(failed);
        }

        /// <summary>
        /// Batch entry. Args: -out file. Makes the file with the Mac shaders of all characters and instruments, see
        /// <see cref="BackgroundHelper.SHARED_SHADER_BUNDLE_NAME"/>.
        /// </summary>
        public static void BuildMacShaders()
        {
            var args = Environment.GetCommandLineArgs();
            string output = args[Array.IndexOf(args, "-out") + 1];
            // The materials tell Unity which variants of the shader to include. Without textures the file stays small.
            var materials = new[] { CUTOUT_MATERIAL, BAND_MATERIAL }.Select((source, i) =>
            {
                var material = new Material(AssetDatabase.LoadAssetAtPath<Material>(source));
                foreach (int id in material.GetTexturePropertyNameIDs()) material.SetTexture(id, null);
                string path = $"Assets/_mac_shaders_{i}.mat";
                AssetDatabase.CreateAsset(material, path);
                return path;
            }).ToArray();
            var shader = AssetDatabase.GetAssetPath(AssetDatabase.LoadAssetAtPath<Material>(BAND_MATERIAL).shader);
            var build = new AssetBundleBuild
            {
                assetBundleName = BackgroundHelper.SHARED_SHADER_BUNDLE_NAME, assetNames = materials.Append(shader).ToArray()
            };
            string folder = Application.temporaryCachePath;
            var built = BuildPipeline.BuildAssetBundles(folder, new[] { build },
                BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneOSX);
            foreach (string path in materials) AssetDatabase.DeleteAsset(path);
            if (built != null) File.Copy(Path.Combine(folder, BackgroundHelper.SHARED_SHADER_BUNDLE_NAME), output, true);
            EditorApplication.Exit(built == null ? 1 : 0);
        }

        private static string Import(string[] fields, string outFolder)
        {
            string glb = fields[0], title = fields[1], kind = fields[2], game = fields[3];
            string[] Extra(int i) => fields.ElementAtOrDefault(i)?.Split(',', StringSplitOptions.RemoveEmptyEntries);
            string band = fields.ElementAtOrDefault(4);
            var roles = Extra(5)?.Select(r => Enum.Parse<VenueCharacter.CharacterType>(r)).ToArray();
            var instruments = Extra(6)?.Select(i => i.Split('='))
                .ToDictionary(i => Enum.Parse<VenueCharacter.CharacterType>(i[0]), i => i[1]);
            string name = Path.GetFileNameWithoutExtension(glb);
            string folder = $"{FOLDER}/{name}";
            string model = $"{folder}/{name}.glb";
            Directory.CreateDirectory(folder);
            File.Copy(glb, model, true);
            AssetDatabase.ImportAsset(model);
            // The importer's own type is out of reach for this assembly.
            var importer = AssetImporter.GetAtPath(model);
            var settings = new SerializedObject(importer);
            settings.FindProperty("m_reverseAxis").intValue = 2; // X: characters keep facing +Z
            settings.ApplyModifiedPropertiesWithoutUndo();
            importer.SaveAndReimport();

            // Built from a copy: the imported asset itself is read-only.
            var instance = (GameObject) PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(model));
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            instance.name = name;
            try
            {
                AssignMaterials(instance, model, folder);
                bool instrument = kind is "Guitar" or "Bass";
                if (instrument) AddAnchors(instance, Enum.Parse<VenueCharacter.CharacterType>(kind));
                else AddCharacter(instance, folder, Enum.Parse<VocalGender>(kind));
                // Lego figures are a metre tall, which the cameras and other band members are not made for
                if (game == "Lego Rock Band") instance.transform.localScale *= 1.6f;

                string path = instrument ? $"{outFolder}/instruments/{name}.yarginst" : $"{outFolder}/characters/{name}.yargchar";
                File.Delete(path); // the exporter only logs its failures
                var prefab = PrefabUtility.SaveAsPrefabAsset(instance, $"{folder}/{name}.prefab");
                string author = game is "Guitar Hero 1" or "Guitar Hero 2" || game.Contains("Rock Band") ? "Harmonix" : "Neversoft";
                if (instrument) BackgroundHelper.ExportInstrument(prefab, path, title, author, game);
                else BackgroundHelper.ExportCharacter(prefab, path, title, author, game, false, string.IsNullOrEmpty(band) ? null : band,
                    roles, instruments);
                instance.SetActive(false);
                if (!instrument) Shoot(prefab, roles, instruments, $"{outFolder}/characters/shots/{name}.png");
                return path;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        /// <summary>
        /// Gives the model the shader of the stock band, which the venues are lit for, and its textures as normal
        /// compressed texture assets.
        /// </summary>
        private static void AssignMaterials(GameObject instance, string model, string folder)
        {
            using var data = new GlbFileParser(model).Parse();
            var gltf = data.GLTF;
            var normalMaps = gltf.materials.Where(m => m.normalTexture is { index: >= 0 })
                .Select(m => gltf.textures[m.normalTexture.index].source!.Value).ToHashSet();
            byte[] Image(int i) => data.GetBytesFromImage(i)!.Value.binary.ToArray();
            var textures = new Texture2D[gltf.images.Count];
            for (int i = 0; i < textures.Length; i++)
            {
                textures[i] = SaveTexture($"{folder}/{i}.png", Image(i), normalMaps.Contains(i));
            }

            var materials = new Dictionary<string, Material>();
            for (int i = 0; i < gltf.materials.Count; i++)
            {
                var source = gltf.materials[i];
                // Many see-through materials are whole clothes, which only a cutout sorts correctly
                bool cutout = source.alphaMode is "MASK" or "BLEND";
                var material = new Material(AssetDatabase.LoadAssetAtPath<Material>(cutout ? CUTOUT_MATERIAL : BAND_MATERIAL));
                var pbr = source.pbrMetallicRoughness;
                Texture2D Map(glTFTextureInfo info) =>
                    info is { index: >= 0 } ? textures[gltf.textures[info.index].source!.Value] : null;
                var albedo = Map(pbr.baseColorTexture);
                var tint = pbr.baseColorFactor is { } factor ? new Color(factor[0], factor[1], factor[2]).gamma : Color.white;
                if (albedo != null && tint != Color.white)
                {
                    // The shader has a tint, but ignores it
                    var image = new Texture2D(2, 2);
                    image.LoadImage(Image(gltf.textures[pbr.baseColorTexture.index].source!.Value));
                    image.SetPixels(image.GetPixels().Select(p => p * tint).ToArray());
                    albedo = SaveTexture($"{folder}/{i}_tinted.png", image.EncodeToPNG(), false);
                }

                foreach (string map in new[] { "_Albedo", "_BaseMap" }) material.SetTexture(map, albedo);
                foreach (string map in new[] { "_Normal_Map", "_BumpMap" }) material.SetTexture(map, Map(source.normalTexture));
                if (source.alphaMode == "MASK") material.SetFloat("_Alpha_Cutoff", source.alphaCutoff);
                material.SetColor("_Specular_Color", new Color(0.15f, 0.15f, 0.15f)); // or they look wet
                material.SetFloat("_Smoothness", 40f); // sharper highlights break up into white specks on these normal maps
                material.SetFloat("_Cull", source.doubleSided ? 0f : 2f);
                AssetDatabase.CreateAsset(material, $"{folder}/{i}.mat");
                materials[GltfMaterialImportUtils.ImportMaterialName(i, source)] = material;
            }

            foreach (var renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                var props = renderer.sharedMaterials.Select((m, i) => (m.name, i)).Where(m => PROPS.Contains(m.name)).ToArray();
                if (props.Length == 0 || renderer.sharedMaterials.Length == 1) continue;
                var mesh = UnityEngine.Object.Instantiate(renderer.sharedMesh);
                foreach (var (_, i) in props) mesh.SetTriangles(Array.Empty<int>(), i);
                AssetDatabase.CreateAsset(mesh, $"{folder}/{renderer.name}.asset");
                renderer.sharedMesh = mesh;
            }

            foreach (var renderer in instance.GetComponentsInChildren<Renderer>())
            {
                renderer.sharedMaterials = renderer.sharedMaterials.Select(m => materials[m.name]).ToArray();
            }
        }

        private static Texture2D SaveTexture(string path, byte[] png, bool normalMap)
        {
            File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter) AssetImporter.GetAtPath(path);
            importer.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.mipMapsPreserveCoverage = !normalMap; // or hair thins out far away
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static void AddCharacter(GameObject instance, string folder, VocalGender gender)
        {
            var all = instance.GetComponentsInChildren<Transform>().ToLookup(t => t.name, StringComparer.OrdinalIgnoreCase);
            Transform Find(string names, string side = "") => names.Split('|')
                .Select(n => all[string.Format(n, side, side == "L" ? "Left" : "Right")].FirstOrDefault())
                .FirstOrDefault(t => t != null);
            var bones = MIDDLE_BONES.Select(b => (b.Bone, Transform: Find(b.Name)))
                .Concat(SIDE_BONES.Select(b => (Bone: b.Left, Transform: Find(b.Name, "L"))))
                .Concat(SIDE_BONES.Select(b => (Bone: b.Right, Transform: Find(b.Name, "R"))))
                .Where(b => b.Transform != null).ToDictionary(b => b.Bone, b => b.Transform);
            MakeTPose(instance.transform, bones);
            var avatar = HumanoidLoader.BuildHumanAvatarFromMap(instance.transform, bones.Select(b => (b.Value, b.Key)));
            if (!avatar.isValid || !avatar.isHuman) throw new InvalidOperationException("not a valid Humanoid");
            AssetDatabase.CreateAsset(avatar, $"{folder}/avatar.asset");
            instance.AddComponent<Animator>().avatar = avatar;

            foreach (var renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                renderer.updateWhenOffscreen = true; // its bounds are those of the rest pose
            }

            var character = instance.AddComponent<VRMCharacter>();
            var sample = AssetDatabase.LoadAssetAtPath<GameObject>(SAMPLE_CHARACTER).GetComponentInChildren<VRMCharacter>();
            EditorUtility.CopySerialized(sample, character);
            character.CharacterGender = gender;
            character.UseCustomAnimations = false;
            var serialized = new SerializedObject(character);
            serialized.FindProperty("_instrumentAttachPoints").arraySize = 0; // those are Ethan's
            serialized.ApplyModifiedPropertiesWithoutUndo();
            AddGuitarAttachPoint(instance, serialized);
        }

        /// <summary>
        /// Humanoid and the hand calibration need a T-pose. Most models stand with their arms halfway down, but some
        /// sit, or are turned. Adds the bones that Humanoid and the microphone need and a few models lack.
        /// </summary>
        private static void MakeTPose(Transform root, Dictionary<HumanBodyBones, Transform> bones)
        {
            var hips = bones[HumanBodyBones.Hips];
            var neck = bones[HumanBodyBones.Neck];
            void AddMissing(HumanBodyBones bone, Transform parent, Vector3 position)
            {
                if (bones.ContainsKey(bone)) return;
                var added = new GameObject(bone.ToString()).transform;
                added.SetParent(parent, false);
                added.SetPositionAndRotation(position, Quaternion.identity);
                bones[bone] = added;
            }

            // A peg leg, and a robe that hides its feet
            foreach (var (thigh, knee, foot) in new[]
            {
                (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
                (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
            })
            {
                Vector3 Down(Transform from, float part) => Vector3.Scale(from.position, new Vector3(1f, 1f - part, 1f));
                AddMissing(knee, bones[thigh], Down(bones[thigh], 0.5f));
                AddMissing(foot, bones[knee], Down(bones[knee], 0.8f));
            }

            float ankle = Mathf.Min(bones[HumanBodyBones.LeftFoot].position.y, bones[HumanBodyBones.RightFoot].position.y);
            var across = bones[HumanBodyBones.LeftUpperLeg].position - bones[HumanBodyBones.RightUpperLeg].position;
            across.y = 0f;
            if (Vector3.Angle(across, Vector3.left) > 10f)
            {
                hips.rotation = Quaternion.Euler(0f, Vector3.SignedAngle(across, Vector3.left, Vector3.up), 0f) * hips.rotation;
            }

            var feet = new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot }.Select(f => (bones[f], bones[f].rotation)).ToArray();
            if (Vector3.Angle(neck.position - hips.position, Vector3.up) > 10f) Aim(hips, neck, Vector3.up);
            foreach (bool left in new[] { true, false })
            {
                Transform Bone(HumanBodyBones ofLeft, HumanBodyBones ofRight) => bones[left ? ofLeft : ofRight];
                var outwards = left ? Vector3.left : Vector3.right;
                var arm = Bone(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm);
                var forearm = Bone(HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm);
                var hand = Bone(HumanBodyBones.LeftHand, HumanBodyBones.RightHand);
                Aim(arm, forearm, outwards);
                Aim(forearm, hand, outwards);
                if (bones.TryGetValue(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal, out var middle))
                {
                    Aim(hand, middle, outwards);
                }

                var knee = Bone(HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg);
                Aim(Bone(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg), knee, Vector3.down);
                Aim(knee, Bone(HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot), Vector3.down);

                // Fingers, thumb to little: how far along the hand and to its front they start, for a forearm of 26 cm
                float size = Vector3.Distance(forearm.position, hand.position) / 0.26f;
                var starts = new[] { (0.04f, 0.04f), (0.09f, 0.03f), (0.09f, 0.01f), (0.09f, -0.01f), (0.08f, -0.03f) };
                for (int finger = 0; finger < starts.Length; finger++)
                {
                    var (along, front) = starts[finger];
                    var parent = hand;
                    for (int i = 0; i < 3; i++)
                    {
                        var bone = (left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal) + finger * 3 + i;
                        var start = parent == hand ? (outwards * along + Vector3.forward * front) * size : outwards * (0.03f * size);
                        AddMissing(bone, parent, parent.position + start);
                        parent = bones[bone];
                    }
                }
            }

            foreach (var (foot, rotation) in feet) foot.rotation = rotation;
            float lowest = Mathf.Min(bones[HumanBodyBones.LeftFoot].position.y, bones[HumanBodyBones.RightFoot].position.y);
            hips.position = new Vector3(root.position.x, hips.position.y + ankle - lowest, root.position.z);
        }

        /// <summary>
        /// Without an attach point the game turns the guitar with the chest bone, whose axes point elsewhere in these
        /// models. Basses use it too.
        /// </summary>
        private static void AddGuitarAttachPoint(GameObject instance, SerializedObject character)
        {
            GuitarInstrumentAnchors.TryComputeDefaultMount(instance.GetComponent<Animator>(),
                GuitarInstrumentAnchors.DefaultReferenceTorsoHeight, out _, out var chest, out var offset, out _);
            var point = new GameObject("AttachPoint_Guitar").transform;
            point.SetParent(chest, false);
            point.SetPositionAndRotation(chest.position + chest.rotation * offset, instance.transform.rotation);

            var points = character.FindProperty("_instrumentAttachPoints");
            points.arraySize = 1;
            var entry = points.GetArrayElementAtIndex(0);
            entry.FindPropertyRelative("Enabled").boolValue = true;
            entry.FindPropertyRelative("Slot").intValue = (int) InstrumentAttachSlot.Guitar;
            entry.FindPropertyRelative("Point").objectReferenceValue = point;
            entry.FindPropertyRelative("Scale").floatValue = 1f;
            entry.FindPropertyRelative("_initialized").boolValue = true;
            character.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// Pictures the character from two sides on the game's own animations, with its instrument.
        /// </summary>
        private static void Shoot(GameObject prefab, VenueCharacter.CharacterType[] roles,
            Dictionary<VenueCharacter.CharacterType, string> instruments, string path)
        {
            const int WIDTH = 300, HEIGHT = 440;
            // Drums and keys belong to a venue, so their players are shown singing
            var role = roles?.FirstOrDefault() is VenueCharacter.CharacterType.Guitar or VenueCharacter.CharacterType.Bass
                ? roles[0]
                : VenueCharacter.CharacterType.Vocals;
            string own = null;
            instruments?.TryGetValue(role, out own);
            own = Path.GetFileNameWithoutExtension(own);
            var slot = new GameObject("Shot").transform;
            var target = RenderTexture.GetTemporary(WIDTH, HEIGHT, 24);
            try
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = Color.gray;
                var light = new GameObject("Light").AddComponent<Light>();
                light.transform.SetParent(slot);
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(35f, 160f, 0f);
                var camera = new GameObject("Camera").AddComponent<Camera>();
                camera.transform.SetParent(slot);
                camera.backgroundColor = new Color(0.4f, 0.45f, 0.5f);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.fieldOfView = 32f;
                camera.targetTexture = target;

                var character = CharacterAssembler.AssembleForPreview(prefab, slot, role,
                    AssetDatabase.LoadAssetAtPath<GameObject>($"{FOLDER}/{own}/{own}.prefab"));
                for (int i = 0; i < 60; i++)
                {
                    character.IKDriver?.Tick(1f / 30f, 0.0);
                    character.GetComponent<Animator>().Update(1f / 30f);
                    character.GetComponent<UnityEngine.Animations.Rigging.RigBuilder>()?.Evaluate(1f / 30f);
                }

                // The animations put the hips at the height of the venue's stage, which is missing here
                var middle = character.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Hips).position;
                camera.Render(); // the first picture comes out empty
                var picture = new Texture2D(WIDTH * 2, HEIGHT, TextureFormat.RGB24, false);
                for (int i = 0; i < 2; i++)
                {
                    camera.transform.position = middle + Quaternion.Euler(0f, i * 60f, 0f) * Vector3.forward * 4.2f;
                    camera.transform.LookAt(middle);
                    camera.Render();
                    RenderTexture.active = target;
                    picture.ReadPixels(new Rect(0, 0, WIDTH, HEIGHT), i * WIDTH, 0);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, picture.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = null;
                UnityEngine.Object.DestroyImmediate(slot.gameObject);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private static void Aim(Transform bone, Transform child, Vector3 direction)
        {
            bone.rotation = Quaternion.FromToRotation(child.position - bone.position, direction) * bone.rotation;
        }

        /// <summary>
        /// Marks where the instrument is held. In Neversoft's games every guitar has its neck in one and the same place,
        /// and every bass too, so the marks are the same for all. They are the default guitar's, moved to this neck.
        /// Harmonix's have bones at both ends of the strings, by which they are moved to that place.
        /// </summary>
        private static void AddAnchors(GameObject instance, VenueCharacter.CharacterType role)
        {
            // The strings run along X at this height; the fretboard's front is at FRONT, and has 24 frets.
            const float STRINGS = 0.423f, FRONT = 0.017f;
            // The wrist when strumming, with the fingers over the pickups, and the point held against the body
            const float STRUM = 0.26f, MOUNT = 0.38f;
            var (nut, end) = role == VenueCharacter.CharacterType.Bass ? (1.158f, 0.463f) : (1.065f, 0.507f);
            var bones = instance.GetComponentsInChildren<Transform>().ToLookup(t => t.name);
            if (bones["bone_nut"].FirstOrDefault() is { } nutBone && bones["bone_bridge"].FirstOrDefault() is { } bridgeBone)
            {
                var model = new GameObject("Model").transform;
                foreach (var child in instance.transform.Cast<Transform>().ToArray()) child.SetParent(model, true);
                model.SetParent(instance.transform, true);
                model.rotation = Quaternion.FromToRotation(nutBone.position - bridgeBone.position, Vector3.left);
                float bridge = nut - (nut - end) / 0.75f;
                model.position += new Vector3(-bridge, STRINGS, FRONT + 0.004f) - bridgeBone.position;
                nut = -nutBone.position.x;
                end = nut - (nut - bridge) * 0.75f;
            }

            float Fret(int fret) => nut - (nut - end) / 0.75f * (1f - Mathf.Pow(2f, -fret / 12f));

            var parent = new GameObject("Anchors").transform;
            parent.SetParent(instance.transform, false);
            Transform Mark(string name, float alongNeck, float up, float forward, Quaternion rotation)
            {
                var mark = new GameObject(name).transform;
                mark.SetParent(parent, false);
                mark.localPosition = new Vector3(-alongNeck, STRINGS + up, FRONT + forward);
                mark.localRotation = rotation;
                return mark;
            }

            var hand = Quaternion.LookRotation(Vector3.forward, Vector3.down);
            var anchors = instance.AddComponent<GuitarInstrumentAnchors>();
            anchors.Role = role;
            anchors.MountKind = InstrumentMountKind.HandheldTorso;
            anchors.MountPoint = Mark("MountPoint", MOUNT, -0.01f, -0.037f,
                Quaternion.LookRotation(new Vector3(-0.075f, -0.222f, 0.972f), new Vector3(-0.34f, 0.922f, 0.184f)));
            // On a bass the hand sits further from the headstock, where the thumb would be behind the nut
            float inwards = role == VenueCharacter.CharacterType.Bass ? 0.05f : 0f;
            anchors.Fret1 = Mark("Fret1", Fret(1) - inwards, -0.12f, -0.09f, hand);
            anchors.Fret20 = Mark("Fret20", Fret(20), -0.08f, -0.077f, hand);
            anchors.StrumTarget = Mark("StrumTarget", STRUM, 0.03f, 0.05f,
                Quaternion.LookRotation(new Vector3(-0.643f, -0.766f, 0f), Vector3.forward));
            anchors.LeftElbowHint = Mark("LeftElbowHint", MOUNT + 0.44f, 0f, -0.248f, Quaternion.identity);
            anchors.RightElbowHint = Mark("RightElbowHint", MOUNT - 0.19f, 0.26f, -0.09f, Quaternion.identity);
            anchors.ReferenceTorsoHeight = GuitarInstrumentAnchors.DefaultReferenceTorsoHeight;
        }
    }
}
