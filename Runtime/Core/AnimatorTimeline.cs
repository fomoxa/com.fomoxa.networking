using System;
using System.Collections.Generic;

namespace Fomoxa.Networking
{
    public sealed class AnimatorTimeline
    {
        private readonly List<TimelineState> states = new List<TimelineState>();
        private readonly Dictionary<string, TimelineState> byPath = new Dictionary<string, TimelineState>(StringComparer.Ordinal);
        private readonly Dictionary<uint, TimelineState> byHash = new Dictionary<uint, TimelineState>();

        internal IReadOnlyList<TimelineState> States => states;

        internal int LayerCount { get; private set; }

        public void AddState(string path, float length, bool loop, int layer = 0, float fade = 0f)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("a timeline state needs the full path of its Animator state", nameof(path));
            }

            if (!(length > 0f) || float.IsInfinity(length))
            {
                throw new ArgumentException($"state {path} needs a length above zero seconds", nameof(length));
            }

            if (layer < 0)
            {
                throw new ArgumentException($"state {path} has a negative layer", nameof(layer));
            }

            if (!(fade >= 0f) || float.IsInfinity(fade))
            {
                throw new ArgumentException($"state {path} needs a fade of zero or more seconds", nameof(fade));
            }

            if (byPath.ContainsKey(path))
            {
                throw new ArgumentException($"the timeline already has state {path}", nameof(path));
            }

            uint hash = Fnv1a.Of(path);
            if (hash == 0)
            {
                throw new ArgumentException($"state {path} hashes to zero, which means no state on the wire; rename the state", nameof(path));
            }

            if (byHash.TryGetValue(hash, out TimelineState other))
            {
                throw new ArgumentException($"states {other.Path} and {path} have the same hash 0x{hash:X8}; rename one of them", nameof(path));
            }

            var state = new TimelineState(path, hash, length, loop, layer, fade);
            states.Add(state);
            byPath.Add(path, state);
            byHash.Add(hash, state);
            LayerCount = Math.Max(LayerCount, layer + 1);
        }

        public void AddEvent(string path, float normalizedTime, string name)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (!byPath.TryGetValue(path, out TimelineState state))
            {
                throw new ArgumentException($"the timeline has no state {path}; add the state before its events", nameof(path));
            }

            if (!(normalizedTime >= 0f && normalizedTime <= 1f))
            {
                throw new ArgumentException($"event times are normalized between 0 and 1, but the event of {path} is at {normalizedTime}", nameof(normalizedTime));
            }

            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException($"the event of {path} at {normalizedTime} needs a name", nameof(name));
            }

            state.Add(new TimelineEvent(normalizedTime, name));
        }

        internal bool HasLayer(int layer)
        {
            foreach (TimelineState state in states)
            {
                if (state.Layer == layer)
                {
                    return true;
                }
            }

            return false;
        }

        internal TimelineState Find(string path)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (!byPath.TryGetValue(path, out TimelineState state))
            {
                throw new ArgumentException($"the animator timeline has no state {path}", nameof(path));
            }

            return state;
        }

        internal bool TryFind(uint hash, out TimelineState state) => byHash.TryGetValue(hash, out state);
    }

    internal sealed class TimelineState
    {
        private readonly List<TimelineEvent> events = new List<TimelineEvent>();

        public TimelineState(string path, uint hash, float length, bool loop, int layer, float fade)
        {
            Path = path;
            Hash = hash;
            Length = length;
            Loop = loop;
            Layer = layer;
            Fade = fade;
        }

        public string Path { get; }

        public uint Hash { get; }

        public float Length { get; }

        public bool Loop { get; }

        public int Layer { get; }

        public float Fade { get; }

        public IReadOnlyList<TimelineEvent> Events => events;

        public void Add(TimelineEvent added)
        {
            int index = events.Count;
            while (index > 0 && events[index - 1].Time > added.Time)
            {
                index--;
            }

            events.Insert(index, added);
        }
    }

    internal readonly struct TimelineEvent
    {
        public TimelineEvent(float time, string name)
        {
            Time = time;
            Name = name;
        }

        public float Time { get; }

        public string Name { get; }
    }
}
