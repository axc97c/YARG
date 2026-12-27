using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Random = System.Random;

namespace YARG.Venue
{
    /// <summary>
    /// Works out who stands where in the crowd of a converted venue, from the flat cards that the venue has. The stage is
    /// at the origin.
    /// </summary>
    public static class CrowdPlaces
    {
        public enum Spirit
        {
            Casual, Normal, Keen
        }

        /// <summary>One of the people who are animated. Each stands in many places.</summary>
        public struct Dancer
        {
            public int Person;
            public Spirit Spirit;
        }

        public struct Place
        {
            public Vector3 Feet;
            public float Size;            // 1 is as tall as the person was made
            public float FeetLight, TopLight; // baked light at the ends of the card
            public float Crowded;         // from 0 to 1, how much the people around keep the light off
            public float Clothes, Chance; // random, from 0 to 1
            public bool Mirrored;
            public int Dancer;
        }

        /// <summary>Height of a card that shows people in their own size, and how far the feet are above its lower end.</summary>
        public const float CARD_HEIGHT = 2.5f, CARD_FEET = 0.15f;

        private const float SMALLEST = 0.92f, LARGEST = 1.06f;
        private const float APART = 0.55f, FARTHEST_MOVE = 0.25f;

        /// <summary>Reads the cards of a mesh: four corners each, which have the middle of the card as their normal.</summary>
        public static IEnumerable<Place> Read(Mesh mesh)
        {
            var (corners, middles, colors) = (mesh.vertices, mesh.normals, mesh.colors);
            for (int i = 0; i + 3 < corners.Length; i += 4)
            {
                float half = 0f, top = 0f, bottom = 0f;
                for (int k = i; k < i + 4; k++)
                {
                    float up = corners[k].y - middles[k].y, light = colors[k].linear.maxColorComponent;
                    half = Mathf.Max(half, up);
                    if (up > 0f) top = Mathf.Max(top, light);
                    else bottom = Mathf.Max(bottom, light);
                }
                yield return new Place
                {
                    Feet = middles[i] + Vector3.down * (half * (1f - 2f * CARD_FEET / CARD_HEIGHT)),
                    // Some games left all but the heads black, as nobody could get close.
                    Size = 2f * half / CARD_HEIGHT, FeetLight = Mathf.Max(bottom, top * 0.3f), TopLight = Mathf.Max(top, bottom * 0.3f)
                };
            }
        }

        /// <summary>Gives everybody a place of their own, a size, clothes and somebody to be.</summary>
        public static void Fill(Place[] places, Dancer[] dancers)
        {
            var random = new Random(1);
            Spread(places);
            for (int i = 0; i < places.Length; i++)
            {
                ref var place = ref places[i];
                // The cards of some venues are far too tall or small for people.
                place.Size = Mathf.Clamp(place.Size, 0.95f, 1.1f) * Mathf.Lerp(SMALLEST, LARGEST, (float) random.NextDouble());
                place.Clothes = (float) random.NextDouble();
                place.Chance = (float) random.NextDouble();
                place.Mirrored = random.Next(2) == 0;
            }
            MeasureCrowding(places);
            Cast(places, dancers, random);
        }

        /// <summary>Moves people out of each other, but not far, because there may be a wall or a railing.</summary>
        private static void Spread(Place[] places)
        {
            var from = places.Select(p => p.Feet).ToArray();
            var near = new Neighbours(1f);
            var push = new Vector3[places.Length];
            for (int round = 0; round < 6; round++)
            {
                near.Clear();
                for (int i = 0; i < places.Length; i++) near.Add(places[i].Feet, i);
                Array.Clear(push, 0, push.Length);
                for (int i = 0; i < places.Length; i++)
                {
                    foreach (int other in near.Around(places[i].Feet))
                    {
                        if (other <= i) continue;
                        var away = places[i].Feet - places[other].Feet;
                        if (Mathf.Abs(away.y) > 0.5f) continue;
                        away.y = 0f;
                        float distance = away.magnitude;
                        if (distance >= APART) continue;
                        // Two at the same spot go any way, as long as it is always the same.
                        var direction = distance > 0.001f ? away / distance : new Vector3(Mathf.Cos(i), 0f, Mathf.Sin(i));
                        var step = direction * ((APART - distance) * 0.25f);
                        push[i] += step;
                        push[other] -= step;
                    }
                }
                for (int i = 0; i < places.Length; i++)
                {
                    var moved = places[i].Feet + Vector3.ClampMagnitude(push[i], 0.1f) - from[i];
                    places[i].Feet = from[i] + Vector3.ClampMagnitude(moved, FARTHEST_MOVE);
                }
            }
        }

        // Those who stand between somebody and the stage count, as that is where the light is from.
        private static void MeasureCrowding(Place[] places)
        {
            var near = new Neighbours(1f);
            for (int i = 0; i < places.Length; i++) near.Add(places[i].Feet, i);
            for (int i = 0; i < places.Length; i++)
            {
                var feet = places[i].Feet;
                var stage = new Vector2(-feet.x, -feet.z).normalized;
                float sum = 0f;
                foreach (int other in near.Around(feet))
                {
                    var to = places[other].Feet - feet;
                    var flat = new Vector2(to.x, to.z);
                    float distance = flat.magnitude;
                    if (other == i || distance > 1f || Mathf.Abs(to.y) > 0.6f) continue;
                    sum += (1f - distance) * (0.6f + 0.4f * Vector2.Dot(flat / Mathf.Max(distance, 0.01f), stage));
                }
                places[i].Crowded = Mathf.Clamp01(sum / 1.5f);
            }
        }

        /// <summary>Puts the keenest people near the stage, and people who look the same far apart.</summary>
        private static void Cast(Place[] places, Dancer[] dancers, Random random)
        {
            var placed = new Neighbours(2f);
            var nearest = new float[dancers.Max(d => d.Person) + 1];
            var best = new List<int>();
            int count = 0;
            foreach (int i in Enumerable.Range(0, places.Length).OrderBy(i => new Vector2(places[i].Feet.x, places[i].Feet.z).sqrMagnitude))
            {
                float back = count++ / (float) places.Length, chance = (float) random.NextDouble();
                var spirit = chance < 1f - 2.5f * back ? Spirit.Keen : chance < (back - 0.4f) * 1.2f ? Spirit.Casual : Spirit.Normal;
                Array.Fill(nearest, float.MaxValue);
                foreach (int other in placed.Around(places[i].Feet))
                {
                    ref float distance = ref nearest[dancers[places[other].Dancer].Person];
                    distance = Mathf.Min(distance, (places[other].Feet - places[i].Feet).sqrMagnitude);
                }

                float farthest = 0f;
                best.Clear();
                for (int d = 0; d < dancers.Length; d++)
                {
                    float distance = nearest[dancers[d].Person];
                    if (dancers[d].Spirit != spirit || distance < farthest) continue;
                    if (distance > farthest) best.Clear();
                    farthest = distance;
                    best.Add(d);
                }
                places[i].Dancer = best[random.Next(best.Count)];
                placed.Add(places[i].Feet, i);
            }
        }

        /// <summary>Finds what is near a place, so that not everybody has to be compared with everybody.</summary>
        private class Neighbours
        {
            private readonly float _size;
            private readonly Dictionary<(int, int), List<int>> _cells = new();

            public Neighbours(float size) => _size = size;

            private (int x, int z) CellOf(Vector3 at) => (Mathf.FloorToInt(at.x / _size), Mathf.FloorToInt(at.z / _size));

            public void Clear()
            {
                foreach (var cell in _cells.Values) cell.Clear();
            }

            public void Add(Vector3 at, int item)
            {
                if (!_cells.TryGetValue(CellOf(at), out var cell)) _cells[CellOf(at)] = cell = new List<int>();
                cell.Add(item);
            }

            /// <summary>Everything within the size of a cell, and some more.</summary>
            public IEnumerable<int> Around(Vector3 at)
            {
                var (x, z) = CellOf(at);
                for (int i = 0; i < 9; i++)
                {
                    if (!_cells.TryGetValue((x + i % 3 - 1, z + i / 3 - 1), out var cell)) continue;
                    foreach (int item in cell) yield return item;
                }
            }
        }
    }
}
