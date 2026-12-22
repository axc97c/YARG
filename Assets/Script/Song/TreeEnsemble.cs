using System;
using System.Collections.Generic;
using System.IO;

namespace YARG.Song
{
    /// <summary>
    /// One exported gradient-boosted model. The constructors are called by the JSON parser, so the parameter names
    /// have to match the file (see docs/auto-difficulty-reduction.md).
    /// </summary>
    public class TreeEnsemble
    {
        public readonly int[] Classes;
        public int ScoreCount => _baseline.Length;

        private readonly double[] _baseline;
        private readonly Tree[][] _trees; // [iteration][class]

        public TreeEnsemble(int[] classes, double[] baseline, Tree[][] trees)
        {
            Classes = classes;
            _baseline = baseline;
            _trees = trees;

            if (Array.Exists(trees, iteration => iteration.Length != baseline.Length))
            {
                throw new InvalidDataException("Every iteration needs one tree per score");
            }
        }

        /// <summary>
        /// The raw score of one class. The binary keep model has a single score, at index 0.
        /// </summary>
        public double Score(float[] features, int classIndex)
        {
            // The order of the additions affects the last bits of the result
            double score = _baseline[classIndex];
            foreach (var iteration in _trees)
            {
                score += iteration[classIndex].Evaluate(features);
            }

            return score;
        }

        public class Tree
        {
            private struct Node
            {
                public int    Feature; // -1 for a leaf
                public bool   IsCategorical;
                public int    Left;
                public int    Right;
                public double Value;      // Leaf value, or the threshold of a numeric split
                public ulong  Categories; // Bit set of the categories that go left
            }

            private readonly Node[] _nodes;

            public Tree(int[] feature, double[] value, int[] left, int[] right, Dictionary<int, int[]> categories)
            {
                _nodes = new Node[feature.Length];
                for (int i = 0; i < _nodes.Length; i++)
                {
                    // Children always come after their parent, so evaluating a tree always ends
                    if (feature[i] >= ReductionFeatures.COUNT || (feature[i] >= 0 &&
                        (left[i] <= i || right[i] <= i || left[i] >= _nodes.Length || right[i] >= _nodes.Length)))
                    {
                        throw new InvalidDataException($"Invalid tree node {i}");
                    }

                    _nodes[i] = new Node
                    {
                        Feature = feature[i], Value = value[i], Left = left[i], Right = right[i],
                    };
                }

                foreach (var (node, goLeft) in categories)
                {
                    _nodes[node].IsCategorical = true;
                    foreach (int category in goLeft)
                    {
                        _nodes[node].Categories |= 1UL << category;
                    }
                }
            }

            public double Evaluate(float[] features)
            {
                int i = 0;
                while (true)
                {
                    ref readonly var node = ref _nodes[i];
                    if (node.Feature < 0)
                    {
                        return node.Value;
                    }

                    float x = features[node.Feature];
                    bool goLeft = node.IsCategorical
                        ? (node.Categories >> (int) x & 1) != 0
                        : x <= node.Value;
                    i = goLeft ? node.Left : node.Right;
                }
            }
        }
    }
}
