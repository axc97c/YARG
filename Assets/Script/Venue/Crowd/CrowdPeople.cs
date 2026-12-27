using System;
using System.IO;
using System.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace YARG.Venue
{
    /// <summary>
    /// The people that the crowds of all converted venues are made of, and their moves. They are in Resources/Crowd, made
    /// by Tools/rock-band-venues/crowd_people.py, so another crowd doesn't need other venues.
    /// </summary>
    [Serializable]
    public class CrowdPeople
    {
        public enum Mood
        {
            Idle, Bad, Ok, Great, Boo, Cheer
        }

        /// <summary>From a beat of one move to that of another.</summary>
        [Serializable]
        public struct Change
        {
            public int clip;
            public float leave, arrive;
        }

        [Serializable]
        public struct Move
        {
            public int mood, tempo; // slow, medium, fast; -1 does not follow the beat
            public int hand;
            public int start, frames;
            public float firstBeat, lastBeat, beatsPerSecond;
            public Change[] next;
            public Vector3[] phone; // in each frame, for moves that hold a hand up all the time

            public Mood Mood => (Mood) mood;
        }

        /// <summary>People with the same skeleton and moves. The picture has three pixels for each bone in each frame.</summary>
        [Serializable]
        public class Kind
        {
            public int bones, frames;
            public Move[] clips;
            [NonSerialized] public Texture2D Poses;
        }

        [Serializable]
        public class Person
        {
            public int kind, offset, vertexCount;
            public int[] hands; // the hand to show for each that a move asks for
            public Part[] parts;
            [NonSerialized] public Mesh Mesh;
            [NonSerialized] public Material[] Materials;
        }

        [Serializable]
        public class Part
        {
            public string texture;
            public bool cut;
            public int offset, indexCount;
        }

        // The names of these fields and those above are the ones in people.json.
        public Kind[] kinds;
        public Person[] people;

        private const string FOLDER = "Crowd/";
        private const int POSES_WIDTH = 2048;
        private const int VERTEX_SIZE = 17 * sizeof(float);

        public static CrowdPeople Load()
        {
            var crowd = JsonUtility.FromJson<CrowdPeople>(Resources.Load<TextAsset>(FOLDER + "people").text);
            for (int i = 0; i < crowd.kinds.Length; i++)
            {
                var kind = crowd.kinds[i];
                int height = (kind.frames * kind.bones * 3 + POSES_WIDTH - 1) / POSES_WIDTH;
                kind.Poses = new Texture2D(POSES_WIDTH, height, TextureFormat.RGBAHalf, false, true) { name = $"Crowd Poses {i}", filterMode = FilterMode.Point };
                var file = Resources.Load<TextAsset>($"{FOLDER}poses_{i}");
                var bytes = file.GetData<byte>();
                kind.Poses.GetPixelData<byte>(0).GetSubArray(0, bytes.Length).CopyFrom(bytes);
                kind.Poses.Apply(false, true);
                Resources.UnloadAsset(file);
            }

            var shader = Shader.Find("YARG/Venue/LiveCrowd");
            var meshes = Resources.Load<TextAsset>(FOLDER + "meshes");
            var data = meshes.GetData<byte>();
            foreach (var person in crowd.people)
            {
                person.Mesh = LoadMesh(person, data);
                person.Materials = person.parts.Select(part =>
                {
                    var material = new Material(shader);
                    material.SetTexture("_BaseMap", Resources.Load<Texture2D>(FOLDER + Path.GetFileNameWithoutExtension(part.texture)));
                    material.SetFloat("_Cutoff", part.cut ? 0.5f : 0f);
                    return material;
                }).ToArray();
            }
            Resources.UnloadAsset(meshes);
            return crowd;
        }

        private static Mesh LoadMesh(Person person, NativeArray<byte> data)
        {
            var mesh = new Mesh { name = "Crowd Person" };
            mesh.SetVertexBufferParams(person.vertexCount,
                new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 4));
            mesh.SetVertexBufferData(data, person.offset, 0, person.vertexCount * VERTEX_SIZE);
            mesh.subMeshCount = person.parts.Length;
            for (int i = 0; i < person.parts.Length; i++)
            {
                var part = person.parts[i];
                mesh.SetIndices(data.GetSubArray(part.offset, part.indexCount * sizeof(int)).Reinterpret<int>(1), MeshTopology.Triangles, i, false);
            }
            mesh.bounds = new Bounds(Vector3.up * 1.2f, Vector3.one * 3f); // the moves are only known to the shader
            mesh.UploadMeshData(true);
            return mesh;
        }

        public void Destroy()
        {
            foreach (var kind in kinds) Object.DestroyImmediate(kind.Poses);
            foreach (var person in people)
            {
                Object.DestroyImmediate(person.Mesh);
                foreach (var material in person.Materials) Object.DestroyImmediate(material);
            }
        }
    }
}
