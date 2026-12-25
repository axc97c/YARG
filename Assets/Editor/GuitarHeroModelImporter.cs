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
    /// Turns characters, guitars and basses exported by Tools/neversoft-characters/extract_models.py (World Tour to
    /// Warriors of Rock) into .yargchar and .yarginst packages. The imported assets are kept out of the repo.
    /// </summary>
    public static class GuitarHeroModelImporter
    {
        private const string FOLDER = "Assets/Authoring/Characters/GuitarHero";
        private const string CUTOUT_MATERIAL = "Assets/Authoring/Characters/Ethan/Materials/hair.mat";
        private const string BAND_MATERIAL = "Assets/Authoring/Venue/Festival/Materials/CSDrummer.mat";
        private const string SAMPLE_CHARACTER = "Assets/Authoring/Characters/Ethan/EthanBass.prefab";

        // All these games use the same skeleton. {0} is L or R. Jaw and eyes are left out, so they keep their rest pose.
        private static readonly (HumanBodyBones Left, HumanBodyBones Right, string Name)[] SIDE_BONES =
        {
            (HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder, "Bone_Collar_{0}"),
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, "bone_bicep_{0}"),
            (HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, "bone_forearm_{0}"),
            (HumanBodyBones.LeftHand, HumanBodyBones.RightHand, "bone_palm_{0}"),
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg, "bone_thigh_{0}"),
            (HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, "bone_knee_{0}"),
            (HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, "bone_ankle_{0}"),
            (HumanBodyBones.LeftToes, HumanBodyBones.RightToes, "Bone_Toe_{0}"),
            (HumanBodyBones.LeftThumbProximal, HumanBodyBones.RightThumbProximal, "Bone_Hand_Thumb_Base_{0}"),
            (HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.RightThumbIntermediate, "Bone_Hand_Thumb_Mid_{0}"),
            (HumanBodyBones.LeftThumbDistal, HumanBodyBones.RightThumbDistal, "Bone_Hand_Thumb_Top_{0}"),
            (HumanBodyBones.LeftIndexProximal, HumanBodyBones.RightIndexProximal, "Bone_Hand_Index_Base_{0}"),
            (HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.RightIndexIntermediate, "Bone_Hand_Index_Mid_{0}"),
            (HumanBodyBones.LeftIndexDistal, HumanBodyBones.RightIndexDistal, "Bone_Hand_Index_Top_{0}"),
            (HumanBodyBones.LeftMiddleProximal, HumanBodyBones.RightMiddleProximal, "Bone_Hand_Middle_Base_{0}"),
            (HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.RightMiddleIntermediate, "Bone_Hand_Middle_Mid_{0}"),
            (HumanBodyBones.LeftMiddleDistal, HumanBodyBones.RightMiddleDistal, "Bone_Hand_Middle_Top_{0}"),
            (HumanBodyBones.LeftRingProximal, HumanBodyBones.RightRingProximal, "Bone_Hand_Ring_Base_{0}"),
            (HumanBodyBones.LeftRingIntermediate, HumanBodyBones.RightRingIntermediate, "Bone_Hand_Ring_Mid_{0}"),
            (HumanBodyBones.LeftRingDistal, HumanBodyBones.RightRingDistal, "Bone_Hand_Ring_Top_{0}"),
            (HumanBodyBones.LeftLittleProximal, HumanBodyBones.RightLittleProximal, "Bone_Hand_Pinkey_Base_{0}"),
            (HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.RightLittleIntermediate, "Bone_Hand_Pinkey_Mid_{0}"),
            (HumanBodyBones.LeftLittleDistal, HumanBodyBones.RightLittleDistal, "Bone_Hand_Pinkey_Top_{0}"),
        };

        private static readonly (HumanBodyBones Bone, string Name)[] MIDDLE_BONES =
        {
            (HumanBodyBones.Hips, "bone_pelvis"),
            (HumanBodyBones.Spine, "bone_stomach_lower"),
            (HumanBodyBones.Chest, "Bone_Stomach_Upper"),
            (HumanBodyBones.UpperChest, "bone_chest"),
            (HumanBodyBones.Neck, "bone_neck"),
            (HumanBodyBones.Head, "bone_head"),
        };

        /// <summary>
        /// Batch entry. Args: -models list.txt -modelsOut folder. Each line of the list: path of the .glb; name to show;
        /// Male, Female, Guitar or Bass; game. For a character optionally also: band, as the start of its venues' names;
        /// roles, its role in the band first; own instruments, which come earlier in the list. Example of these:
        /// GHM; Guitar; Guitar=GHM_kirk_guitar.yarginst
        /// Each character's picture goes to the folder shots in the output folder.
        /// </summary>
        public static void Run()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name) => args[Array.IndexOf(args, name) + 1];
            int failed = 0;
            BackgroundHelper.ExportMacShaders = false; // Rock Hero has no Mac version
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

                string path = $"{outFolder}/{name}.{(instrument ? "yarginst" : "yargchar")}";
                File.Delete(path); // the exporter only logs its failures
                var prefab = PrefabUtility.SaveAsPrefabAsset(instance, $"{folder}/{name}.prefab");
                if (instrument) BackgroundHelper.ExportInstrument(prefab, path, title, "Neversoft", game);
                else BackgroundHelper.ExportCharacter(prefab, path, title, "Neversoft", game, false, string.IsNullOrEmpty(band) ? null : band,
                    roles, instruments);
                instance.SetActive(false);
                if (!instrument) Shoot(prefab, roles, instruments, $"{outFolder}/shots/{name}.png");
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
                var tint = new Color(pbr.baseColorFactor[0], pbr.baseColorFactor[1], pbr.baseColorFactor[2]).gamma;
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
            var bones = instance.GetComponentsInChildren<Transform>()
                .ToDictionary(t => t.name, StringComparer.OrdinalIgnoreCase);
            foreach (string side in new[] { "L", "R" })
            {
                Transform Bone(string name) => bones[$"{name}_{side}"];
                // The models stand with their arms halfway down; Humanoid and the hand calibration need a T-pose.
                var outwards = side == "L" ? Vector3.left : Vector3.right;
                Aim(Bone("bone_bicep"), Bone("bone_forearm"), outwards);
                Aim(Bone("bone_forearm"), Bone("bone_palm"), outwards);
                Aim(Bone("bone_palm"), Bone("Bone_Hand_Middle_Base"), outwards);
                var foot = Bone("bone_ankle").rotation;
                Aim(Bone("bone_thigh"), Bone("bone_knee"), Vector3.down);
                Aim(Bone("bone_knee"), Bone("bone_ankle"), Vector3.down);
                Bone("bone_ankle").rotation = foot;
            }

            var map = MIDDLE_BONES
                .Concat(SIDE_BONES.Select(b => (b.Left, string.Format(b.Name, "L"))))
                .Concat(SIDE_BONES.Select(b => (b.Right, string.Format(b.Name, "R"))))
                // Aerosmith's singer has no toes, which Humanoid doesn't need
                .Where(b => bones.ContainsKey(b.Item2) || !b.Item2.StartsWith("Bone_Toe"))
                .Select(b => (bones[b.Item2], b.Item1));
            var avatar = HumanoidLoader.BuildHumanAvatarFromMap(instance.transform, map);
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
            // A drummer needs a venue's drums, so is shown singing
            var role = roles is { Length: > 0 } && roles[0] != VenueCharacter.CharacterType.Drums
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
        /// Marks where the instrument is held. In these games every guitar has its neck in one and the same place, and
        /// every bass too, so the marks are the same for all. They are the default guitar's, moved to this neck.
        /// </summary>
        private static void AddAnchors(GameObject instance, VenueCharacter.CharacterType role)
        {
            // The strings run along X at this height; the fretboard's front is at FRONT, and has 24 frets.
            const float STRINGS = 0.423f, FRONT = 0.017f;
            // The wrist when strumming, with the fingers over the pickups, and the point held against the body
            const float STRUM = 0.26f, MOUNT = 0.38f;
            var (nut, end) = role == VenueCharacter.CharacterType.Bass ? (1.158f, 0.463f) : (1.065f, 0.507f);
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
