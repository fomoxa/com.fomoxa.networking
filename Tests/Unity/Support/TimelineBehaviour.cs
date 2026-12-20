using System.Collections.Generic;
using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed class TimelineBehaviour : NetworkBehaviour
    {
        public static readonly List<string> Fired = new List<string>();

        public static AnimatorTimeline Timeline { get; set; }

        public static void Clear()
        {
            Fired.Clear();
            Timeline = null;
        }

        public override void OnStartServer() => Attach();

        public override void OnStartClient() => Attach();

        protected override void OnAnimatorEvent(string name, int layer) => Fired.Add($"{name} {layer}");

        private void Attach()
        {
            if (Timeline != null)
            {
                GetBehaviour<NetworkAnimator>().Timeline = Timeline;
            }
        }
    }
}
