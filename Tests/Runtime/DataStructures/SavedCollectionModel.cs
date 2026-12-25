// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using NUnit.Framework;

    /// <summary>
    /// States the order in which a collection saves its entries: those of the previous save first,
    /// tracked additions last. The entries themselves come from a class library reference collection.
    /// </summary>
    internal sealed class SavedCollectionModel
    {
        private readonly StringComparison _comparison;
        private readonly List<string> _savedOrder = new();
        private readonly List<string> _addedOrder = new();
        private readonly StringBuilder _history = new();
        private bool _orderIsKnown;

        public SavedCollectionModel(StringComparison comparison)
        {
            _comparison = comparison;
        }

        public void Note(string step)
        {
            _history.Append(step).Append(' ');
        }

        public void Added(string name)
        {
            _addedOrder.Add(name);
        }

        public void Removed(string name)
        {
            int index = IndexOf(_addedOrder, name);
            if (0 <= index)
            {
                _addedOrder.RemoveAt(index);
            }
        }

        public void ForgetAdditionOrder()
        {
            _addedOrder.Clear();
        }

        public void ForgetSavedOrder()
        {
            _savedOrder.Clear();
            _addedOrder.Clear();
            _orderIsKnown = false;
        }

        public void VerifyEntries(string subject, List<string> expected, List<string> actual)
        {
            List<string> sortedExpected = new(expected);
            List<string> sortedActual = new(actual);
            sortedExpected.Sort(StringComparer.Ordinal);
            sortedActual.Sort(StringComparer.Ordinal);
            CollectionAssert.AreEqual(
                sortedExpected,
                sortedActual,
                $"{subject} entries after: {_history}"
            );
        }

        public void VerifyOrder(List<string> live, List<string> saved)
        {
            string details =
                $"previous [{string.Join(",", _savedOrder)}] added [{string.Join(",", _addedOrder)}] "
                + $"saved [{string.Join(",", saved)}] after: {_history}";
            if (_orderIsKnown)
            {
                int position = 0;
                foreach (string previous in _savedOrder)
                {
                    if (0 <= IndexOf(live, previous))
                    {
                        AssertName(previous, saved, position, details);
                        ++position;
                    }
                }

                position = saved.Count;
                for (int index = _addedOrder.Count - 1; 0 <= index; --index)
                {
                    if (IndexOf(_savedOrder, _addedOrder[index]) < 0)
                    {
                        --position;
                        AssertName(_addedOrder[index], saved, position, details);
                    }
                }
            }

            _savedOrder.Clear();
            _savedOrder.AddRange(saved);
            _addedOrder.Clear();
            // An empty save can load as a collection that has never been saved, which has no order yet.
            _orderIsKnown = 0 < saved.Count;
        }

        private void AssertName(string expected, List<string> saved, int position, string details)
        {
            Assert.IsTrue(
                string.Equals(expected, saved[position], _comparison),
                $"Position {position} should hold {expected}: {details}"
            );
        }

        private int IndexOf(List<string> names, string name)
        {
            for (int index = 0; index < names.Count; ++index)
            {
                if (string.Equals(names[index], name, _comparison))
                {
                    return index;
                }
            }

            return -1;
        }
    }
}
