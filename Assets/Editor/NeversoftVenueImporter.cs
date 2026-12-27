using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using YARG.Venue;
using Object = UnityEngine.Object;

namespace YARG.Editor
{
    /// <summary>
    /// Turns a Guitar Hero or Rock Band venue exported by Tools/neversoft-venues or Tools/harmonix into a scene that
    /// <see cref="VenuePilotBuilder"/> can add the band and cameras to. The exported folder has to be inside
    /// Assets; the scene is saved in it, named after it. The venue assets are kept out of the repo like the other ports.
    /// </summary>
    public static class NeversoftVenueImporter
    {
        private const string SHADER = "YARG/Venue/NeversoftVenue";
        private const string BEAM_SHADER = "YARG/Venue/NeversoftBeam";

        // Lightmaps leave headroom for the game's own lights; this brings the baked light up to a similar level.
        private const float LIGHTMAP_SCALE = 3f;

        [Serializable]
        private class Zone
        {
            public ZoneMaterial[] materials;
            public ZoneMesh[] meshes;
            public Marker[] markers;
            public ZoneLight[] lights;
            public Beam[] beams;
            public CueColors cues;
        }

        /// <summary>Colours of the game's own lighting cues, three numbers each; empty for Guitar Hero.</summary>
        [Serializable]
        private class CueColors
        {
            public float[] warm, cool, dissonant, harmonious, silhouette;
        }

        [Serializable]
        private class ZoneMaterial
        {
            public string name, baseMap, lightMap, layerMap, layerMask, layerMap2, layerMask2;
            public bool lit, sky, doubleSided, multiply;
            public int layers, billboard, blend, order;
            public float cutoff, glow;
            public float[] color, layerColor, layerColor2, tiles, scroll;
        }

        [Serializable]
        private class ZoneMesh
        {
            public string name;
            public int material, offset, vertexCount, indexCount;
        }

        [Serializable]
        private class Marker
        {
            public string name;
            public float[] position;
        }

        [Serializable]
        private class ZoneLight
        {
            public float[] position, color;
            public float intensity;
        }

        [Serializable]
        private class Beam
        {
            public float[] position, direction;
            public float radius, endRadius;
        }

        /// <summary>Batch entry. Args: -venueFolders Assets/.../GH5_Vegas;Assets/.../GHWT_Bayou</summary>
        public static void Run()
        {
            var args = Environment.GetCommandLineArgs();
            try
            {
                foreach (string folder in args[Array.IndexOf(args, "-venueFolders") + 1].Split(';'))
                {
                    Import(folder);
                }

                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        private static void Import(string folder)
        {
            AssetDatabase.Refresh();
            var zone = JsonUtility.FromJson<Zone>(File.ReadAllText($"{folder}/venue.json"));
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            int layer = LayerMask.NameToLayer("Venue");

            GameObject Add(string name, Transform parent)
            {
                var go = new GameObject(name) { layer = layer };
                go.transform.SetParent(parent, false);
                return go;
            }

            var venue = Add("Venue", null);
            var geometry = Add("Geometry", venue.transform).transform;
            var materials = CreateMaterials(folder, zone);
            var meshes = CreateMeshes(folder, zone);
            for (int i = 0; i < meshes.Length; i++)
            {
                bool crowd = zone.materials[zone.meshes[i].material].billboard == 2;
                var go = Add(crowd ? VenuePilotBuilder.SPRITE_CROWD : meshes[i].name, geometry);
                go.AddComponent<MeshFilter>().sharedMesh = meshes[i];
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = materials[zone.meshes[i].material];
                renderer.shadowCastingMode = ShadowCastingMode.Off; // shadows are baked
            }

            AddLiveCrowd(folder, zone, meshes, materials, geometry);

            // Without this the builder would add a crowd to the venues that have none.
            if (zone.materials.All(m => m.billboard != 2)) Add(VenuePilotBuilder.SPRITE_CROWD, geometry);

            foreach (var marker in zone.markers)
            {
                Add(marker.name, venue.transform).transform.position = Vector(marker.position);
            }

            // The game lit the band with these; the venue around it is baked.
            Vector3 bandCentre = zone.markers.Aggregate(Vector3.zero, (sum, m) => sum + Vector(m.position)) / zone.markers.Length;
            foreach (var source in zone.lights)
            {
                var light = Add("Band Light", venue.transform).AddComponent<Light>();
                light.transform.position = Vector(source.position);
                light.transform.LookAt(bandCentre + Vector3.up);
                light.type = LightType.Spot;
                light.spotAngle = 100f;
                light.innerSpotAngle = 60f;
                light.range = 25f;
                light.color = Tint(source.color);
                // The game's lights do not fade over the stage; this gives the same brightness at its centre.
                light.intensity = source.intensity * (bandCentre - light.transform.position).sqrMagnitude;
            }

            AddLightManager(zone.cues, Add("Light Manager", venue.transform));
            AddBeams(folder, zone, bandCentre, Add("Light Beams", venue.transform));

            var volume = Add("Global Volume", venue.transform).AddComponent<Volume>();
            volume.isGlobal = true;

            // The builder expects the venue's original view.
            var camera = Add("Camera", venue.transform).AddComponent<Camera>();
            camera.transform.position = bandCentre + new Vector3(0f, 3f, 12f);
            camera.transform.LookAt(bandCentre);
            var manager = new SerializedObject(venue.AddComponent<BundleBackgroundManager>());
            manager.FindProperty("mainCamera").objectReferenceValue = camera;
            manager.ApplyModifiedPropertiesWithoutUndo();

            AssetDatabase.SaveAssets();
            string path = $"{folder}/{Path.GetFileName(folder)}.unity";
            EditorSceneManager.SaveScene(scene, path);
            Debug.Log($"[NeversoftVenue] {path}: {meshes.Length} meshes, {materials.Length} materials");
        }

        [Serializable]
        private class CrowdFile
        {
            public CrowdKind[] kinds;
            public CrowdPerson[] people;
        }

        [Serializable]
        private class CrowdKind
        {
            public int bones, frames;
            public CrowdClip[] clips;
        }

        [Serializable]
        private class CrowdClip
        {
            public int mood, tempo, hand, start, frames;
            public float firstBeat, lastBeat, beatsPerSecond;
            public CrowdChange[] next;
        }

        [Serializable]
        private class CrowdChange
        {
            public int clip;
            public float leave, arrive;
        }

        [Serializable]
        private class CrowdPerson
        {
            public string name;
            public int kind, offset, vertexCount;
            public int[] hands;
            public CrowdPart[] parts;
        }

        [Serializable]
        private class CrowdPart
        {
            public string texture;
            public bool cut;
            public int offset, indexCount;
        }

        /// <summary>Has the cards show 3D people, for venues that Tools/rock-band-venues/crowd_people.py exported them of.</summary>
        private static void AddLiveCrowd(string folder, Zone zone, Mesh[] meshes, Material[] materials, Transform geometry)
        {
            int cards = Array.FindIndex(zone.meshes, m => zone.materials[m.material].billboard == 2);
            if (cards < 0 || !File.Exists($"{folder}/crowd/people.json")) return;

            var file = JsonUtility.FromJson<CrowdFile>(File.ReadAllText($"{folder}/crowd/people.json"));
            var blob = File.ReadAllBytes($"{folder}/crowd/people.bytes");
            var shader = Shader.Find("YARG/Venue/LiveCrowd");
            var assets = new System.Collections.Generic.List<Object>();

            var poses = file.kinds.Select((kind, i) =>
            {
                const int width = 2048;
                int height = Mathf.Max(1, (kind.frames * kind.bones * 3 + width - 1) / width);
                var texture = new Texture2D(width, height, TextureFormat.RGBAHalf, false, true) { name = $"Crowd Poses {i}", filterMode = FilterMode.Point };
                var pixels = new byte[width * height * 8];
                File.ReadAllBytes($"{folder}/crowd/poses_{i}.bytes").CopyTo(pixels, 0);
                texture.SetPixelData(pixels, 0);
                texture.Apply(false);
                assets.Add(texture);
                return texture;
            }).ToArray();

            var people = file.people.Select(source =>
            {
                var mesh = new Mesh { name = source.name };
                mesh.SetVertexBufferParams(source.vertexCount,
                    new VertexAttributeDescriptor(VertexAttribute.Position),
                    new VertexAttributeDescriptor(VertexAttribute.Normal),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord0),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 4));
                mesh.SetVertexBufferData(blob, source.offset, 0, source.vertexCount * 17 * sizeof(float));
                mesh.subMeshCount = source.parts.Length;
                for (int i = 0; i < source.parts.Length; i++)
                {
                    var indices = new int[source.parts[i].indexCount];
                    Buffer.BlockCopy(blob, source.parts[i].offset, indices, 0, indices.Length * sizeof(int));
                    mesh.SetIndices(indices, MeshTopology.Triangles, i, false);
                }
                mesh.bounds = new Bounds(Vector3.up * 1.2f, Vector3.one * 3f); // the moves are only known to the shader
                assets.Add(mesh);

                var looks = source.parts.Select(part =>
                {
                    var m = new Material(shader) { name = Path.GetFileNameWithoutExtension(part.texture) };
                    m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{folder}/crowd/{part.texture}"));
                    m.SetFloat("_Cutoff", part.cut ? 0.5f : 0f);
                    m.SetFloat("_Glow", zone.materials[zone.meshes[cards].material].glow);
                    assets.Add(m);
                    return m;
                }).ToArray();
                return new LiveCrowd.Person { Kind = source.kind, Mesh = mesh, Materials = looks, Hands = source.hands };
            }).ToArray();
            SaveAll($"{folder}/LiveCrowd.asset", assets.ToArray());

            // The cards show the picture that is drawn while playing instead of the ready-made one.
            var material = materials[zone.meshes[cards].material];
            material.SetTexture("_BaseMap", null);
            material.SetVector("_Tiles", new Vector4(1f, 2f, 0f, 0f));

            var (corners, middles, colors) = (meshes[cards].vertices, meshes[cards].normals, meshes[cards].colors);
            float top = corners.Take(4).Max(c => c.y), bottom = corners.Take(4).Min(c => c.y);
            float Light(float y) => colors[Enumerable.Range(0, 4).First(i => corners[i].y == y)].linear.g;

            var crowd = geometry.Find(VenuePilotBuilder.SPRITE_CROWD).gameObject.AddComponent<LiveCrowd>();
            crowd.CardRenderer = crowd.GetComponent<MeshRenderer>();
            crowd.Shade = new Vector4(Light(bottom), Light(top), top - bottom, 0.15f);
            crowd.People = people;
            crowd.Dancers = Enumerable.Range(0, LiveCrowd.COLUMNS * LiveCrowd.ROWS).Select(i => new LiveCrowd.Dancer
            {
                // Everybody twice, in different spirits
                Person = i < 16 ? i * 2 : i < 48 ? i - 16 : (i - 48) * 2 + 1,
                Spirit = i < 16 ? LiveCrowd.Spirit.Keen : i < 48 ? LiveCrowd.Spirit.Normal : LiveCrowd.Spirit.Casual
            }).ToArray();
            crowd.Kinds = file.kinds.Select((kind, i) => new LiveCrowd.Kind
            {
                Poses = poses[i], Bones = kind.bones,
                Moves = kind.clips.Select(c => new LiveCrowd.Move
                {
                    Mood = (LiveCrowd.Mood) c.mood, Tempo = c.tempo, Hand = c.hand, Start = c.start, Frames = c.frames,
                    FirstBeat = c.firstBeat, LastBeat = c.lastBeat, BeatsPerSecond = c.beatsPerSecond,
                    Changes = c.next.Select(n => new LiveCrowd.Change { Move = n.clip, Leave = n.leave, Arrive = n.arrive }).ToArray()
                }).ToArray()
            }).ToArray();
            crowd.Cards = Cast(Enumerable.Range(0, corners.Length / 4).Select(i => middles[i * 4]).ToArray(), crowd.Dancers);

            meshes[cards].SetUVs(0, corners.Select((corner, i) =>
            {
                var (offset, dancer) = (corner - middles[i], crowd.Cards[i / 4].Dancer);
                return new Vector4((dancer % LiveCrowd.COLUMNS + (offset.x < 0f ? 1f : 0f)) / LiveCrowd.COLUMNS,
                    (dancer / LiveCrowd.COLUMNS + (offset.y < 0f ? 1f : 0f)) / LiveCrowd.ROWS);
            }).ToArray());
            EditorUtility.SetDirty(meshes[cards]);
        }

        /// <summary>Puts the keenest people near the stage, which is at the origin, and people who look the same far apart.</summary>
        private static LiveCrowd.Card[] Cast(Vector3[] places, LiveCrowd.Dancer[] dancers)
        {
            var random = new System.Random(1);
            var cards = new LiveCrowd.Card[places.Length];
            var placed = new System.Collections.Generic.List<int>();
            foreach (int i in Enumerable.Range(0, places.Length).OrderBy(i => new Vector2(places[i].x, places[i].z).sqrMagnitude))
            {
                float back = placed.Count / (float) places.Length, chance = (float) random.NextDouble();
                var spirit = chance < 1f - 2.5f * back ? LiveCrowd.Spirit.Keen : chance < (back - 0.4f) * 1.2f ? LiveCrowd.Spirit.Casual : LiveCrowd.Spirit.Normal;
                var nearest = dancers.Select(_ => float.MaxValue).ToArray(); // of each person
                foreach (int other in placed)
                {
                    int person = dancers[cards[other].Dancer].Person;
                    nearest[person] = Mathf.Min(nearest[person], (places[other] - places[i]).sqrMagnitude);
                }
                var best = Enumerable.Range(0, dancers.Length).Where(d => dancers[d].Spirit == spirit)
                    .OrderBy(_ => random.Next()).OrderByDescending(d => nearest[dancers[d].Person]).Take(4).ToArray();
                cards[i] = new LiveCrowd.Card { Middle = places[i], Dancer = best[random.Next(best.Length)] };
                placed.Add(i);
            }
            return cards;
        }

        /// <summary>Runs the chart's lighting cues, in the venue's own colours or those of the Guitar Hero 3 venues.</summary>
        private static void AddLightManager(CueColors cues, GameObject go)
        {
            var manager = new SerializedObject(go.AddComponent<LightManager>());
            void Colors(string name, float[] own, params Color[] colors)
            {
                if (own is { Length: > 0 }) colors = Own(own);
                var list = manager.FindProperty(name);
                list.arraySize = colors.Length;
                for (int i = 0; i < colors.Length; i++) list.GetArrayElementAtIndex(i).colorValue = colors[i];
            }

            static Color[] Own(float[] c) => Enumerable.Range(0, c.Length / 3).Select(i => new Color(c[i * 3], c[i * 3 + 1], c[i * 3 + 2])).ToArray();

            Colors("_warmColors", cues?.warm, new(1f, 0f, 0f), new(1f, 0.42f, 0f), new(0.99f, 1f, 0f));
            Colors("_coolColors", cues?.cool, new(0f, 0.08f, 1f), new(0.06f, 0.94f, 1f), new(0f, 1f, 0.07f));
            Colors("_dissonantColors", cues?.dissonant, new(0.06f, 0.94f, 1f), new(1f, 0.25f, 0f), new(0f, 0.17f, 1f), new(1f, 0f, 0.64f));
            Colors("_harmoniousColors", cues?.harmonious, new(1f, 0.43f, 0f), new(1f, 0.86f, 0f), new(1f, 0.87f, 0.59f), new(0.35f, 0.45f, 1f));
            manager.FindProperty("_silhouetteColor").colorValue = cues?.silhouette is { Length: 3 } ? Own(cues.silhouette)[0] : new Color(0.06f, 0.94f, 1f);
            manager.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>The visible beams of the stage lamps, in the colours of the chart's cues for their side of the stage.</summary>
        private static void AddBeams(string folder, Zone zone, Vector3 bandCentre, GameObject parent)
        {
            var sides = zone.beams.GroupBy(b => (b.position[0] - bandCentre.x) switch
            {
                < -2f => VenueLightLocation.Left,
                > 2f => VenueLightLocation.Right,
                _ => VenueLightLocation.Center
            }).ToArray();
            if (sides.Length == 0) return;

            var manager = new SerializedObject(parent.AddComponent<NeonLightManager>());
            var list = manager.FindProperty("_neonMaterialsFullColor");
            list.arraySize = sides.Length;
            var assets = new Object[sides.Length * 2];
            for (int i = 0; i < sides.Length; i++)
            {
                string name = $"Beams {sides[i].Key}";
                var beams = sides[i].ToArray();
                var corners = new[] { new Vector2(-1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-1f, 1f) };
                var mesh = new Mesh { name = name };
                mesh.SetVertices(beams.SelectMany(b => Enumerable.Repeat(Vector(b.position), 4)).ToArray());
                mesh.SetNormals(beams.SelectMany(b => Enumerable.Repeat(Vector(b.direction), 4)).ToArray());
                mesh.SetUVs(0, beams.SelectMany(b => corners.Select(c => new Vector4(c.x, c.y, b.radius, b.endRadius))).ToArray());
                mesh.SetIndices(Enumerable.Range(0, beams.Length * 4).ToArray(), MeshTopology.Quads, 0);
                var bounds = mesh.bounds;
                foreach (var b in beams) bounds.Encapsulate(Vector(b.position) + Vector(b.direction));
                bounds.Expand(4f); // they sway
                mesh.bounds = bounds;

                var material = new Material(Shader.Find(BEAM_SHADER)) { name = name };
                var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)) { layer = parent.layer };
                go.transform.SetParent(parent.transform, false);
                go.GetComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;

                var entry = list.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("Material").objectReferenceValue = material;
                entry.FindPropertyRelative("Location").intValue = (int) sides[i].Key;
                (assets[i * 2], assets[i * 2 + 1]) = (mesh, material);
            }

            SaveAll($"{folder}/Beams.asset", assets);
            manager.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Material[] CreateMaterials(string folder, Zone zone)
        {
            var shader = Shader.Find(SHADER);
            foreach (string map in zone.materials.Select(m => m.lightMap).Where(m => m.Length > 0).Distinct())
            {
                // Lightmap atlases bleed between their islands when shrunk.
                var importer = (TextureImporter) AssetImporter.GetAtPath($"{folder}/textures/{map}.png");
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
            }

            var crowd = (TextureImporter) AssetImporter.GetAtPath($"{folder}/textures/crowd.png");
            crowd.maxTextureSize = 8192;
            crowd.mipMapsPreserveCoverage = true; // or far away people thin out
            crowd.alphaIsTransparency = true;
            crowd.SaveAndReimport();

            Texture Map(string name) => name.Length > 0
                ? AssetDatabase.LoadAssetAtPath<Texture2D>($"{folder}/textures/{name}.png") : null;

            var materials = zone.materials.Select(source =>
            {
                var m = new Material(shader) { name = source.name };
                m.SetTexture("_BaseMap", Map(source.baseMap));
                m.SetTexture("_LayerMap", Map(source.layerMap));
                m.SetTexture("_LayerMask", Map(source.layerMask));
                m.SetTexture("_LayerMap2", Map(source.layerMap2));
                m.SetTexture("_LayerMask2", Map(source.layerMask2));
                m.SetTexture("_LightMap", Map(source.lightMap));
                m.SetColor("_BaseColor", Tint(source.color));
                m.SetColor("_LayerColor", Tint(source.layerColor));
                m.SetColor("_LayerColor2", Tint(source.layerColor2));
                m.SetFloat("_Layers", source.layers);
                m.SetFloat("_Multiply", source.multiply ? 1f : 0f);
                m.SetVector("_Tiles", Vector4(source.tiles));
                m.SetVector("_Scroll", Vector4(source.scroll));
                m.SetFloat("_Billboard", source.billboard);
                m.SetFloat("_Cutoff", source.cutoff);
                m.SetFloat("_BakedScale", source.lightMap.Length > 0 ? LIGHTMAP_SCALE : 1f);
                m.SetFloat("_Glow", source.glow);
                m.SetFloat("_Lit", source.lit ? 1f : 0f);
                m.SetFloat("_Sky", source.sky ? 1f : 0f);

                bool add = source.blend == 1, alpha = source.blend == 3;
                m.SetFloat("_SrcBlend", (float) (add || alpha ? BlendMode.SrcAlpha : BlendMode.One));
                m.SetFloat("_DstBlend", (float) (add ? BlendMode.One : alpha ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
                m.SetFloat("_ZWrite", add || alpha || source.sky ? 0f : 1f);
                m.SetFloat("_Cull", (float) (add || alpha || source.sky || source.doubleSided || source.billboard > 0 || source.cutoff > 0f ? CullMode.Off : CullMode.Back));
                // The builder takes everything from Transparent up as not solid, which goes for the crowd too.
                m.renderQueue = add || alpha || source.billboard > 0 ? (int) RenderQueue.Transparent + source.order
                    : source.sky ? (int) RenderQueue.Background
                    : (int) (source.cutoff > 0f ? RenderQueue.AlphaTest : RenderQueue.Geometry);
                return m;
            }).ToArray();
            SaveAll($"{folder}/Materials.asset", materials);
            return materials;
        }

        private static Mesh[] CreateMeshes(string folder, Zone zone)
        {
            var data = File.ReadAllBytes($"{folder}/meshes.bytes");
            var layout = new[]
            {
                new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 4)
            };
            var meshes = zone.meshes.Select((source, n) =>
            {
                var mesh = new Mesh { name = $"{source.name}_{n}" };
                mesh.SetVertexBufferParams(source.vertexCount, layout);
                mesh.SetVertexBufferData(data, source.offset, 0, source.vertexCount * VERTEX_SIZE);
                var indices = new int[source.indexCount];
                Buffer.BlockCopy(data, source.offset + source.vertexCount * VERTEX_SIZE, indices, 0, indices.Length * sizeof(int));
                mesh.indexFormat = source.vertexCount > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
                mesh.SetIndices(indices, MeshTopology.Triangles, 0);
                mesh.RecalculateBounds();
                return mesh;
            }).ToArray();
            SaveAll($"{folder}/Meshes.asset", meshes);
            return meshes;
        }

        // Bytes per vertex in meshes.bytes: position, normal, colour, six UV sets.
        private const int VERTEX_SIZE = 76;

        internal static void SaveAll(string path, Object[] assets)
        {
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(assets[0], path);
            foreach (var asset in assets.Skip(1)) AssetDatabase.AddObjectToAsset(asset, path);
        }

        private static Vector3 Vector(float[] v) => new(v[0], v[1], v[2]);

        private static Vector4 Vector4(float[] v) => new(v[0], v[1], v[2], v[3]);

        private static Color Tint(float[] c) => new(c[0], c[1], c[2], c[3]);
    }
}
