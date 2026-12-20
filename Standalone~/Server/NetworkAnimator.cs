using System;
using System.Collections.Generic;
using System.Text;
using Fomoxa.Networking.Messaging;

namespace Fomoxa.Networking
{
    public sealed class NetworkAnimator : NetworkBehaviour
    {
        private readonly Dictionary<string, (AnimatorParameterKind Kind, int Index)> parameters = new Dictionary<string, (AnimatorParameterKind Kind, int Index)>(StringComparer.Ordinal);
        private readonly float[] floats;
        private readonly int[] ints;
        private readonly bool[] bools;
        private readonly float[] layerWeights;
        private readonly int triggerCount;
        private readonly int layerCount;
        private readonly uint layout;
        private NetworkState networkState;
        private AnimatorStateFilter layoutFilter;
        private bool layoutReported;
        private bool ownerLayoutReported;
        private readonly AnimatorTimelinePlayer timeline;
        private float speed = 1f;
        private bool ownerAuthority;

        public NetworkAnimator(AnimatorLayout layout, float floatStep = 0.01f, bool ownerAuthority = false)
        {
            if (layout == null)
            {
                throw new ArgumentNullException(nameof(layout));
            }

            FloatStep = floatStep;
            this.ownerAuthority = ownerAuthority;
            timeline = new AnimatorTimelinePlayer(Core, () => speed);
            var description = new StringBuilder();
            int floatCount = 0;
            int intCount = 0;
            int boolCount = 0;
            foreach ((string name, AnimatorParameterKind kind) in layout.Parameters)
            {
                AnimatorLayoutHash.Append(description, name, kind);
                switch (kind)
                {
                    case AnimatorParameterKind.Float:
                        parameters.Add(name, (kind, floatCount++));
                        break;
                    case AnimatorParameterKind.Integer:
                        parameters.Add(name, (kind, intCount++));
                        break;
                    case AnimatorParameterKind.Bool:
                        parameters.Add(name, (kind, boolCount++));
                        break;
                    default:
                        parameters.Add(name, (kind, triggerCount++));
                        break;
                }
            }

            layerCount = layout.LayerCount;
            this.layout = AnimatorLayoutHash.Finish(description, layerCount);
            floats = new float[floatCount];
            ints = new int[intCount];
            bools = new bool[boolCount];
            layerWeights = new float[layerCount - 1];
            Shape();
        }

        public float FloatStep { get; }

        public bool OwnerAuthority
        {
            get => networkState != null ? networkState.OwnerAuthority : ownerAuthority;
            set
            {
                if (value && timeline.Timeline != null)
                {
                    throw new InvalidOperationException("the animator has a Timeline, which the server drives; it cannot also take its state from the owner");
                }

                if (networkState == null)
                {
                    ownerAuthority = value;
                    return;
                }

                networkState.OwnerAuthority = value;
            }
        }

        public AnimatorTimeline Timeline
        {
            get => timeline.Timeline;
            set
            {
                if (value != null && OwnerAuthority)
                {
                    throw new InvalidOperationException("OwnerAuthority is on, so the owner decides the Animator; turn it off before setting a Timeline");
                }

                if (value != null && value.LayerCount > layerCount)
                {
                    throw new InvalidOperationException($"the Timeline has states on layer {value.LayerCount - 1}, but the AnimatorLayout has {layerCount} layers");
                }

                timeline.Use(value);
            }
        }

        public float Speed
        {
            get => speed;
            set => speed = value;
        }

        internal AnimatorState State { get; } = new AnimatorState();

        public void Play(string path) => timeline.Play(path);

        public string GetCurrentState(int layer = 0) => timeline.CurrentState(layer);

        public float GetNormalizedTime(int layer = 0) => timeline.NormalizedTime(layer);

        public bool IsFinished(int layer = 0) => timeline.IsFinished(layer);

        public override void OnStartServer() => timeline.Refresh();

        public override void OnStopServer() => timeline.Stop();

        public void SetFloat(string name, float value) => floats[IndexOf(name, AnimatorParameterKind.Float)] = value;

        public void SetInteger(string name, int value) => ints[IndexOf(name, AnimatorParameterKind.Integer)] = value;

        public void SetBool(string name, bool value) => bools[IndexOf(name, AnimatorParameterKind.Bool)] = value;

        public float GetFloat(string name) => floats[IndexOf(name, AnimatorParameterKind.Float)];

        public int GetInteger(string name) => ints[IndexOf(name, AnimatorParameterKind.Integer)];

        public bool GetBool(string name) => bools[IndexOf(name, AnimatorParameterKind.Bool)];

        public void SetTrigger(string name)
        {
            int index = IndexOf(name, AnimatorParameterKind.Trigger);
            if (networkState != null && networkState.OwnerDriven)
            {
                throw new InvalidOperationException($"its owner decides the Animator, so the server cannot fire trigger {name}; send an RPC to the owner and call SetTrigger there");
            }

            State.Triggers[index] = unchecked((byte)(State.Triggers[index] + 1));
        }

        public void ResetTrigger(string name) => IndexOf(name, AnimatorParameterKind.Trigger);

        public void SetLayerWeight(int layer, float weight)
        {
            if (layer < 0 || layer >= layerCount)
            {
                throw new ArgumentOutOfRangeException(nameof(layer), layer, $"the layout has {layerCount} layers");
            }

            if (layer > 0)
            {
                layerWeights[layer - 1] = weight;
            }
        }

        internal override void OnRegisterState(NetworkState state)
        {
            state.Use(state.Protocol.AnimatorCodec, State, OnStateReceived);
            networkState = state;
            state.OwnerAuthority = ownerAuthority;
            state.OwnerStateFilter = layoutFilter ??= AcceptsOwnerLayout;
        }

        internal override void PrepareState()
        {
            Shape();
            State.Speed = speed;
            for (int index = 0; index < floats.Length; index++)
            {
                State.Floats[index] = Round(floats[index]);
            }

            for (int index = 0; index < ints.Length; index++)
            {
                State.Ints[index] = ints[index];
            }

            for (int index = 0; index < bools.Length; index++)
            {
                State.Bools[index] = bools[index];
            }

            for (int index = 0; index < layerWeights.Length; index++)
            {
                State.LayerWeights[index] = layerWeights[index];
            }

            for (int layer = 0; layer < layerCount; layer++)
            {
                State.LayerStates[layer] = 0;
            }

            if (timeline.Timeline != null)
            {
                timeline.Write(State.LayerStates, State.LayerStarts);
            }
        }

        internal override void OnResetForReuse()
        {
            speed = 1f;
            timeline.Clear();
            Array.Clear(floats, 0, floats.Length);
            Array.Clear(ints, 0, ints.Length);
            Array.Clear(bools, 0, bools.Length);
            Array.Clear(layerWeights, 0, layerWeights.Length);
            State.Speed = 0f;
            Clear(State.Floats, 0f);
            Clear(State.Ints, 0);
            Clear(State.Bools, false);
            Clear(State.Triggers, (byte)0);
            Clear(State.LayerStates, 0);
            Clear(State.LayerStarts, (byte)0);
            Clear(State.LayerWeights, 0f);
        }

        private void OnStateReceived(AnimatorState previous)
        {
            if (networkState == null || !networkState.OwnerDriven || State.Layout == 0)
            {
                return;
            }

            if (State.Layout != layout)
            {
                if (!layoutReported)
                {
                    layoutReported = true;
                    NetworkManager?.Log.Error($"Fomoxa: a NetworkAnimator received Animator state with layout 0x{State.Layout:X8}, but its layout is 0x{layout:X8}; the parameters differ between the owner and the server, so the state is not applied");
                }

                return;
            }

            speed = State.Speed;
            CopyInto(State.Floats, floats);
            CopyInto(State.Ints, ints);
            CopyInto(State.Bools, bools);
            CopyInto(State.LayerWeights, layerWeights);
        }

        private bool AcceptsOwnerLayout(AnimatorState accepted, AnimatorState incoming)
        {
            if (incoming.Layout == layout)
            {
                return true;
            }

            if (!ownerLayoutReported)
            {
                ownerLayoutReported = true;
                NetworkManager?.Log.Error($"Fomoxa: a NetworkAnimator received Animator state with layout 0x{incoming.Layout:X8} from its owner, but its layout is 0x{layout:X8}; the parameters differ between the owner and the server, so the owner's state is dropped");
            }

            return false;
        }

        private int IndexOf(string name, AnimatorParameterKind kind)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            if (!parameters.TryGetValue(name, out (AnimatorParameterKind Kind, int Index) parameter))
            {
                throw new ArgumentException($"the Animator layout has no parameter {name}", nameof(name));
            }

            if (parameter.Kind != kind)
            {
                throw new ArgumentException($"parameter {name} is a {parameter.Kind} parameter, not a {kind} parameter", nameof(name));
            }

            return parameter.Index;
        }

        private void Shape()
        {
            State.Layout = layout;
            Resize(State.Floats, floats.Length, 0f);
            Resize(State.Ints, ints.Length, 0);
            Resize(State.Bools, bools.Length, false);
            Resize(State.Triggers, triggerCount, (byte)0);
            Resize(State.LayerWeights, layerWeights.Length, 0f);
            Resize(State.LayerStates, layerCount, 0);
            Resize(State.LayerStarts, layerCount, (byte)0);
        }

        private float Round(float value) => FloatStep > 0 ? MathF.Round(value / FloatStep) * FloatStep : value;

        private static void CopyInto<T>(List<T> source, T[] target)
        {
            for (int index = 0; index < target.Length && index < source.Count; index++)
            {
                target[index] = source[index];
            }
        }

        private static void Resize<T>(List<T> values, int count, T value)
        {
            if (values.Count > count)
            {
                values.RemoveRange(count, values.Count - count);
            }

            while (values.Count < count)
            {
                values.Add(value);
            }
        }

        private static void Clear<T>(List<T> values, T value)
        {
            for (int index = 0; index < values.Count; index++)
            {
                values[index] = value;
            }
        }
    }
}
