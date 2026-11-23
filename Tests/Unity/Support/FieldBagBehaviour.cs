using System.Collections.Generic;
using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed partial class FieldBagBehaviour : NetworkBehaviour
    {
        public readonly List<string> Changes = new List<string>();

        [NetworkState(Index = 3, OnChanged = nameof(OnTagsChanged))]
        public readonly NetworkSet<int> Tags = new NetworkSet<int>();

        private void OnTagsChanged(NetworkSetOperation operation, int oldItem, int newItem) => Changes.Add($"tags {operation} {oldItem} {newItem}");
    }
}
