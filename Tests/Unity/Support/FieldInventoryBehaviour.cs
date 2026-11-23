using System.Collections.Generic;
using System.Linq;
using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed partial class FieldInventoryBehaviour : NetworkBehaviour
    {
        public readonly List<string> Changes = new List<string>();

        [NetworkState(OnChanged = nameof(OnGoldChanged))]
        public uint Gold;

        [NetworkState(Index = 1, OnChanged = nameof(OnItemsChanged))]
        public readonly NetworkList<uint> Items = new NetworkList<uint>();

        [NetworkState(Index = 0, OnChanged = nameof(OnBadgesChanged))]
        public readonly NetworkDictionary<string, GeneratedNotice> Badges = new NetworkDictionary<string, GeneratedNotice>();

        public string StartedWith { get; private set; }

        public string Describe() =>
            $"gold {Gold} items [{string.Join(",", Items)}] badges [{string.Join(",", Badges.OrderBy(entry => entry.Key).Select(entry => $"{entry.Key}={entry.Value.Value}"))}]";

        public override void OnStartClient()
        {
            StartedWith = Describe();
        }

        private void OnGoldChanged(uint previous, uint current) => Changes.Add($"gold {previous}->{current}");

        private void OnItemsChanged(NetworkListOperation operation, int index, uint oldItem, uint newItem) => Changes.Add($"items {operation} {index} {oldItem} {newItem} gold {Gold}");

        private void OnBadgesChanged(NetworkDictionaryOperation operation, string key, GeneratedNotice oldValue, GeneratedNotice newValue) => Changes.Add($"badges {operation} {key} {oldValue?.Value} {newValue?.Value}");
    }
}
