using System;
using System.Collections.Generic;
using Fomoxa.Networking.Objects;

namespace Fomoxa.Networking
{
    internal sealed class AnimatorTimelinePlayer
    {
        private readonly EntityBehaviour owner;
        private readonly Func<float> speed;
        private LayerRun[] runs = Array.Empty<LayerRun>();
        private ServerEntities registeredWith;

        public AnimatorTimelinePlayer(EntityBehaviour owner, Func<float> speed)
        {
            this.owner = owner;
            this.speed = speed;
        }

        public AnimatorTimeline Timeline { get; private set; }

        public bool Playing
        {
            get
            {
                foreach (LayerRun run in runs)
                {
                    if (run.State != null)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public void Use(AnimatorTimeline timeline)
        {
            if (timeline == Timeline)
            {
                return;
            }

            if (Playing)
            {
                throw new InvalidOperationException("the animator is playing a timeline state; set Timeline before the first Play, or after the object returns to its pool");
            }

            Timeline = timeline;
            runs = timeline != null ? new LayerRun[timeline.LayerCount] : Array.Empty<LayerRun>();
            Refresh();
        }

        public TimelineState Play(string path)
        {
            if (Timeline == null)
            {
                throw new InvalidOperationException("the animator has no Timeline; set one before calling Play");
            }

            TimelineState state = Timeline.Find(path);
            if (owner.ServerEntities == null)
            {
                throw new InvalidOperationException($"Play({path}) runs on the server; clients follow the state the server sends");
            }

            ref LayerRun run = ref runs[state.Layer];
            run.State = state;
            run.Elapsed = 0;
            run.First = true;
            run.Finished = false;
            run.Starts = unchecked((byte)(run.Starts + 1));
            return state;
        }

        public string CurrentState(int layer) => InRange(layer) ? runs[layer].State?.Path : null;

        public float NormalizedTime(int layer)
        {
            if (!InRange(layer) || runs[layer].State == null)
            {
                return 0f;
            }

            LayerRun run = runs[layer];
            return (float)Math.Min(1.0, run.Elapsed / run.State.Length);
        }

        public bool IsFinished(int layer) => InRange(layer) && runs[layer].Finished;

        public void Write(List<int> layerStates, List<byte> layerStarts)
        {
            for (int layer = 0; layer < runs.Length && layer < layerStates.Count; layer++)
            {
                if (!Timeline.HasLayer(layer))
                {
                    continue;
                }

                layerStates[layer] = runs[layer].State != null ? unchecked((int)runs[layer].State.Hash) : 0;
                if (layer < layerStarts.Count)
                {
                    layerStarts[layer] = runs[layer].Starts;
                }
            }
        }

        public void Clear()
        {
            for (int layer = 0; layer < runs.Length; layer++)
            {
                runs[layer] = default;
            }
        }

        public void Refresh()
        {
            ServerEntities entities = Timeline != null ? owner.ServerEntities : null;
            if (entities == registeredWith)
            {
                return;
            }

            registeredWith?.RemoveTimeline(this);
            registeredWith = entities;
            registeredWith?.AddTimeline(this);
        }

        public void Stop()
        {
            registeredWith?.RemoveTimeline(this);
            registeredWith = null;
        }

        internal void Advance(float delta)
        {
            float scale = speed();
            double step = scale > 0f ? (double)delta * scale : 0.0;
            for (int layer = 0; layer < runs.Length; layer++)
            {
                AdvanceLayer(layer, step);
            }
        }

        private void AdvanceLayer(int layer, double step)
        {
            TimelineState state = runs[layer].State;
            if (state == null || runs[layer].Finished)
            {
                return;
            }

            byte starts = runs[layer].Starts;
            bool inclusive = runs[layer].First;
            runs[layer].First = false;
            double length = state.Length;
            double before = runs[layer].Elapsed;
            double after = before + step;
            if (!state.Loop)
            {
                if (after >= length)
                {
                    after = length;
                    runs[layer].Finished = true;
                }

                runs[layer].Elapsed = after;
                Fire(state, layer, starts, before / length, after / length, inclusive, closedEnd: true, wrapsAtOne: false);
                return;
            }

            if (after < length)
            {
                runs[layer].Elapsed = after;
                Fire(state, layer, starts, before / length, after / length, inclusive, closedEnd: true, wrapsAtOne: true);
                return;
            }

            if (!Fire(state, layer, starts, before / length, 1.0, inclusive, closedEnd: false, wrapsAtOne: true))
            {
                return;
            }

            after -= length;
            while (after >= length)
            {
                if (!Fire(state, layer, starts, 0.0, 1.0, true, closedEnd: false, wrapsAtOne: true))
                {
                    return;
                }

                after -= length;
            }

            runs[layer].Elapsed = after;
            Fire(state, layer, starts, 0.0, after / length, true, closedEnd: true, wrapsAtOne: true);
        }

        private bool Fire(TimelineState state, int layer, byte starts, double from, double to, bool inclusiveStart, bool closedEnd, bool wrapsAtOne)
        {
            IReadOnlyList<TimelineEvent> events = state.Events;
            for (int index = 0; index < events.Count; index++)
            {
                if (!IsRunning(layer, state, starts))
                {
                    return false;
                }

                double time = wrapsAtOne && events[index].Time >= 1f ? 0.0 : events[index].Time;
                bool afterStart = inclusiveStart ? time >= from : time > from;
                bool beforeEnd = closedEnd ? time <= to : time < to;
                if (afterStart && beforeEnd)
                {
                    owner.RaiseAnimatorEvent(events[index].Name, layer);
                }
            }

            return IsRunning(layer, state, starts);
        }

        private bool IsRunning(int layer, TimelineState state, byte starts) => runs[layer].State == state && runs[layer].Starts == starts;

        private bool InRange(int layer) => layer >= 0 && layer < runs.Length;

        private struct LayerRun
        {
            public TimelineState State;
            public double Elapsed;
            public bool First;
            public bool Finished;
            public byte Starts;
        }
    }
}
