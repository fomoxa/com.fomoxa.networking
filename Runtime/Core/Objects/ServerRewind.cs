using System;
using System.Collections.Generic;
using System.Numerics;
using Fomoxa.Networking.Sessions;

namespace Fomoxa.Networking.Objects
{
    internal sealed class ServerRewind
    {
        private readonly ServerSession session;
        private readonly ServerObjects objects;
        private readonly Dictionary<uint, EntityRecord> spawned;
        private readonly Dictionary<EntityRecord, History> histories = new Dictionary<EntityRecord, History>();
        private readonly List<EntityRecord> gone = new List<EntityRecord>();
        private readonly List<IRewindTarget> posed = new List<IRewindTarget>();
        private int capacity = 31;
        private bool hasRecorded;
        private uint newestTick;
        private bool rewinding;

        public ServerRewind(ServerSession session, ServerObjects objects, Dictionary<uint, EntityRecord> spawned)
        {
            this.session = session;
            this.objects = objects;
            this.spawned = spawned;
        }

        public Action Posed { get; set; }

        public int Capacity
        {
            get => capacity;
            set
            {
                if (value < 2)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), value, "the lag compensation history keeps at least two ticks");
                }

                if (value != capacity)
                {
                    capacity = value;
                    histories.Clear();
                }
            }
        }

        public int HistoryCount => histories.Count;

        public static int CapacityFor(TimeSpan history, int tickRate) => Math.Max(2, (int)Math.Ceiling(history.TotalSeconds * tickRate) + 1);

        public void Record(uint tick)
        {
            foreach (EntityRecord record in spawned.Values)
            {
                if (!(record.Representation is IRewindTargets owner) || !owner.LagCompensated)
                {
                    continue;
                }

                if (!histories.TryGetValue(record, out History history))
                {
                    history = new History(capacity);
                    histories.Add(record, history);
                }

                history.Record(tick, owner);
            }

            foreach (KeyValuePair<EntityRecord, History> pair in histories)
            {
                if (pair.Value.NewestTick != tick)
                {
                    gone.Add(pair.Key);
                }
            }

            foreach (EntityRecord record in gone)
            {
                histories.Remove(record);
            }

            gone.Clear();
            newestTick = tick;
            hasRecorded = true;
        }

        public void Clear()
        {
            histories.Clear();
            hasRecorded = false;
        }

        public void Rewind(ulong peerId, double viewTick, Action callback)
        {
            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }

            if (double.IsNaN(viewTick) || double.IsInfinity(viewTick))
            {
                throw new ArgumentOutOfRangeException(nameof(viewTick), viewTick, "the view tick is a finite number");
            }

            if (rewinding)
            {
                throw new InvalidOperationException("Rewind was called from inside a Rewind callback");
            }

            rewinding = true;
            try
            {
                if (hasRecorded && !session.IsLocalPeer(peerId))
                {
                    Pose(peerId, viewTick);
                }

                callback();
            }
            finally
            {
                bool restored = posed.Count > 0;
                foreach (IRewindTarget target in posed)
                {
                    target.ClearQueryPose();
                }

                posed.Clear();
                if (restored)
                {
                    Posed?.Invoke();
                }

                rewinding = false;
            }
        }

        private void Pose(ulong peerId, double viewTick)
        {
            foreach (KeyValuePair<EntityRecord, History> pair in histories)
            {
                EntityRecord record = pair.Key;
                if (record.OwnerId == peerId || !objects.IsObserver(record.ObjectId, peerId))
                {
                    continue;
                }

                double tick = Math.Min(viewTick - InterpolationTicksOf(record), newestTick);
                pair.Value.Pose(tick, posed);
            }

            if (posed.Count > 0)
            {
                Posed?.Invoke();
            }
        }

        private static int InterpolationTicksOf(EntityRecord record)
        {
            foreach (EntityBehaviour behaviour in record.Representation.EntityBehaviourList())
            {
                if (behaviour.TransformSlot != null)
                {
                    return behaviour.TransformSlot.Sync.InterpolationTicks;
                }
            }

            return 0;
        }

        private sealed class History
        {
            private readonly List<IRewindTarget> targets = new List<IRewindTarget>();
            private readonly Frame[] frames;
            private int start;
            private int count;

            public History(int capacity)
            {
                frames = new Frame[capacity];
                for (int index = 0; index < capacity; index++)
                {
                    frames[index] = new Frame();
                }
            }

            public uint NewestTick => count == 0 ? 0 : At(count - 1).Tick;

            public void Record(uint tick, IRewindTargets owner)
            {
                targets.Clear();
                owner.CollectRewindTargets(targets);
                Frame frame;
                if (count < frames.Length)
                {
                    frame = frames[(start + count) % frames.Length];
                    count++;
                }
                else
                {
                    frame = frames[start];
                    start = (start + 1) % frames.Length;
                }

                frame.Fill(tick, targets);
            }

            public void Pose(double tick, List<IRewindTarget> posed)
            {
                if (count == 0 || targets.Count == 0)
                {
                    return;
                }

                Frame oldest = At(0);
                if (tick < oldest.Tick && count < frames.Length)
                {
                    return;
                }

                Frame before = oldest;
                Frame after = oldest;
                for (int index = 0; index < count; index++)
                {
                    Frame frame = At(index);
                    if (frame.Tick <= tick)
                    {
                        before = frame;
                        after = frame;
                        continue;
                    }

                    after = frame;
                    break;
                }

                float fraction = after.Tick > before.Tick ? (float)((tick - before.Tick) / (after.Tick - before.Tick)) : 0f;
                fraction = Math.Max(0f, Math.Min(1f, fraction));
                for (int index = 0; index < targets.Count; index++)
                {
                    if (index >= before.Length || index >= after.Length)
                    {
                        continue;
                    }

                    Vector3 position = Vector3.Lerp(before.Positions[index], after.Positions[index], fraction);
                    Quaternion rotation = Quaternion.Slerp(before.Rotations[index], after.Rotations[index], fraction);
                    IRewindTarget target = targets[index];
                    target.SetQueryPose(position, rotation);
                    posed.Add(target);
                }
            }

            private Frame At(int index) => frames[(start + index) % frames.Length];
        }

        private sealed class Frame
        {
            public uint Tick;
            public int Length;
            public Vector3[] Positions = Array.Empty<Vector3>();
            public Quaternion[] Rotations = Array.Empty<Quaternion>();

            public void Fill(uint tick, List<IRewindTarget> targets)
            {
                Tick = tick;
                Length = targets.Count;
                if (Positions.Length < Length)
                {
                    Positions = new Vector3[Length];
                    Rotations = new Quaternion[Length];
                }

                for (int index = 0; index < Length; index++)
                {
                    targets[index].ReadPose(out Positions[index], out Rotations[index]);
                }
            }
        }
    }
}
