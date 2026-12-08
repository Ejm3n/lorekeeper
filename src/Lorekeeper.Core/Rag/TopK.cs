using System;
using System.Collections.Generic;

namespace Lorekeeper.Core.Rag
{
    /// <summary>
    /// Keeps the k best items of a stream in O(n log k) time and O(k) memory with a binary min-heap:
    /// the root is the worst of the current best, so each new item is compared against it once.
    /// (netstandard2.1 has no PriorityQueue, and a full sort would be O(n log n).)
    /// Ties are broken by <paramref name="tieBreaker"/> so results are deterministic.
    /// </summary>
    internal sealed class TopK<T>
    {
        private readonly int _k;
        private readonly Comparison<T> _tieBreaker;
        private readonly List<KeyValuePair<double, T>> _heap;

        public TopK(int k, Comparison<T> tieBreaker)
        {
            if (k < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(k));
            }

            _k = k;
            _tieBreaker = tieBreaker ?? throw new ArgumentNullException(nameof(tieBreaker));
            _heap = new List<KeyValuePair<double, T>>(k + 1);
        }

        public void Offer(double score, T item)
        {
            var entry = new KeyValuePair<double, T>(score, item);
            if (_heap.Count < _k)
            {
                _heap.Add(entry);
                SiftUp(_heap.Count - 1);
            }
            else if (Compare(entry, _heap[0]) > 0)
            {
                _heap[0] = entry;
                SiftDown(0);
            }
        }

        /// <summary>Best first.</summary>
        public List<KeyValuePair<double, T>> ToSortedList()
        {
            var result = new List<KeyValuePair<double, T>>(_heap);
            result.Sort((a, b) => Compare(b, a));
            return result;
        }

        // Positive when a is better than b. Higher score wins; on equal scores the tie-breaker decides.
        private int Compare(KeyValuePair<double, T> a, KeyValuePair<double, T> b)
        {
            var byScore = a.Key.CompareTo(b.Key);
            return byScore != 0 ? byScore : -_tieBreaker(a.Value, b.Value);
        }

        private void SiftUp(int index)
        {
            while (index > 0)
            {
                var parent = (index - 1) / 2;
                if (Compare(_heap[index], _heap[parent]) >= 0)
                {
                    return;
                }

                Swap(index, parent);
                index = parent;
            }
        }

        private void SiftDown(int index)
        {
            while (true)
            {
                var left = (2 * index) + 1;
                var right = left + 1;
                var smallest = index;
                if (left < _heap.Count && Compare(_heap[left], _heap[smallest]) < 0)
                {
                    smallest = left;
                }

                if (right < _heap.Count && Compare(_heap[right], _heap[smallest]) < 0)
                {
                    smallest = right;
                }

                if (smallest == index)
                {
                    return;
                }

                Swap(index, smallest);
                index = smallest;
            }
        }

        private void Swap(int a, int b)
        {
            var tmp = _heap[a];
            _heap[a] = _heap[b];
            _heap[b] = tmp;
        }
    }
}
