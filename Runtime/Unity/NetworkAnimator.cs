using System;
using System.Collections.Generic;
using System.Text;
using Fomoxa.Networking.Messaging;
using Fomoxa.Unity;
using UnityEngine;

namespace Fomoxa.Networking
{
    [RequireComponent(typeof(Animator))]
    [Icon(FomoxaIcon.Path)]
    public sealed class NetworkAnimator : NetworkBehaviour
    {
        [SerializeField] private Animator animator;
        [SerializeField] private float floatStep = 0.01f;
        [SerializeField] private bool ownerAuthority;

        private readonly List<int> floatHashes = new List<int>();
        private readonly List<int> intHashes = new List<int>();
        private readonly List<int> boolHashes = new List<int>();
        private readonly List<int> triggerHashes = new List<int>();
        private readonly Dictionary<int, int> triggerIndexes = new Dictionary<int, int>();
        private readonly Dictionary<int, AnimatorParameterKind> parameterKinds = new Dictionary<int, AnimatorParameterKind>();
        private bool layoutRead;
        private bool layoutReported;
        private bool ownerLayoutReported;
        private bool timelineStateReported;
        private NetworkState networkState;
        private AnimatorTimelinePlayer timelinePlayer;
        private bool spawnStatesPending;
        private AnimatorStateFilter coreStateFilter;
        private uint layout;
        private int layerCount;

        public Animator Animator => animator != null ? animator : animator = GetComponent<Animator>();

        public float FloatStep => floatStep;

        public bool OwnerAuthority
        {
            get => networkState != null ? networkState.OwnerAuthority : ownerAuthority;
            set
            {
                if (value && timelinePlayer?.Timeline != null)
                {
                    throw new InvalidOperationException($"{name}: the animator has a Timeline, which the server drives; it cannot also take its state from the owner");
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
            get => timelinePlayer?.Timeline;
            set
            {
                if (value != null && OwnerAuthority)
                {
                    throw new InvalidOperationException($"{name}: OwnerAuthority is on, so the owner decides the Animator; turn it off before setting a Timeline");
                }

                if (value != null)
                {
                    EnsureLayout();
                    if (value.LayerCount > layerCount)
                    {
                        throw new InvalidOperationException($"{name}: the Timeline has states on layer {value.LayerCount - 1}, but the Animator has {layerCount} layers");
                    }
                }

                TimelinePlayer.Use(value);
                if (value != null && spawnStatesPending)
                {
                    ApplySpawnStates();
                }
            }
        }

        public AnimatorStateFilter OwnerStateFilter { get; set; }

        public float Speed
        {
            get => Animator.speed;
            set => Animator.speed = value;
        }

        internal AnimatorState State { get; } = new AnimatorState();

        private AnimatorTimelinePlayer TimelinePlayer => timelinePlayer ??= new AnimatorTimelinePlayer(Core, () => Animator.speed);

        public void Play(string path) => PlayOnAnimator(TimelinePlayer.Play(path));

        public string GetCurrentState(int layer = 0) => timelinePlayer?.CurrentState(layer);

        public float GetNormalizedTime(int layer = 0) => timelinePlayer != null ? timelinePlayer.NormalizedTime(layer) : 0f;

        public bool IsFinished(int layer = 0) => timelinePlayer != null && timelinePlayer.IsFinished(layer);

        public void SetTrigger(string name) => SetTrigger(Animator.StringToHash(name), name);

        public void SetTrigger(int hash) => SetTrigger(hash, hash.ToString());

        public void ResetTrigger(string name) => Animator.ResetTrigger(HashOf(name, AnimatorParameterKind.Trigger));

        public void SetFloat(string name, float value) => Animator.SetFloat(HashOf(name, AnimatorParameterKind.Float), value);

        public void SetInteger(string name, int value) => Animator.SetInteger(HashOf(name, AnimatorParameterKind.Integer), value);

        public void SetBool(string name, bool value) => Animator.SetBool(HashOf(name, AnimatorParameterKind.Bool), value);

        public float GetFloat(string name) => Animator.GetFloat(HashOf(name, AnimatorParameterKind.Float));

        public int GetInteger(string name) => Animator.GetInteger(HashOf(name, AnimatorParameterKind.Integer));

        public bool GetBool(string name) => Animator.GetBool(HashOf(name, AnimatorParameterKind.Bool));

        public void SetLayerWeight(int layer, float weight)
        {
            EnsureLayout();
            if (layer < 0 || layer >= layerCount)
            {
                throw new ArgumentOutOfRangeException(nameof(layer), layer, $"{this.name}: the Animator has {layerCount} layers");
            }

            Animator.SetLayerWeight(layer, weight);
        }

        public override void OnStartServer() => timelinePlayer?.Refresh();

        public override void OnStopServer() => timelinePlayer?.Stop();

        public override void OnStartClient()
        {
            if (!CanApply())
            {
                return;
            }

            ApplyParameters();
            spawnStatesPending = true;
        }

        internal override void OnClientStarted()
        {
            if (spawnStatesPending)
            {
                ApplySpawnStates();
            }
        }

        internal override void OnResetForReuse()
        {
            timelinePlayer?.Clear();
            spawnStatesPending = false;
            Clear(State.LayerStarts, (byte)0);
            State.Speed = 0f;
            Clear(State.Floats, 0f);
            Clear(State.Ints, 0);
            Clear(State.Bools, false);
            Clear(State.Triggers, (byte)0);
            Clear(State.LayerStates, 0);
            Clear(State.LayerWeights, 0f);
        }

        internal override void PrepareState()
        {
            EnsureShape();
            Animator target = Animator;
            State.Speed = target.speed;
            for (int index = 0; index < floatHashes.Count; index++)
            {
                State.Floats[index] = Round(target.GetFloat(floatHashes[index]));
            }

            for (int index = 0; index < intHashes.Count; index++)
            {
                State.Ints[index] = target.GetInteger(intHashes[index]);
            }

            for (int index = 0; index < boolHashes.Count; index++)
            {
                State.Bools[index] = target.GetBool(boolHashes[index]);
            }

            for (int layer = 1; layer < layerCount; layer++)
            {
                State.LayerWeights[layer - 1] = target.GetLayerWeight(layer);
            }

            for (int layer = 0; layer < layerCount; layer++)
            {
                State.LayerStates[layer] = target.GetCurrentAnimatorStateInfo(layer).fullPathHash;
            }

            if (timelinePlayer?.Timeline != null)
            {
                timelinePlayer.Write(State.LayerStates, State.LayerStarts);
            }
        }

        internal override void OnRegisterState(NetworkState state)
        {
            EnsureLayout();
            state.Use(state.Protocol.AnimatorCodec, State, OnStateReceived);
            networkState = state;
            state.OwnerAuthority = ownerAuthority;
            state.OwnerStateFilter = CoreStateFilter;
        }

        private void SetTrigger(int hash, string description)
        {
            EnsureLayout();
            if (!triggerIndexes.TryGetValue(hash, out int index))
            {
                throw new ArgumentException($"{name}: the Animator has no trigger parameter {description}", nameof(hash));
            }

            if (networkState != null && networkState.OwnerDriven)
            {
                throw new InvalidOperationException($"{name}: its owner decides the Animator, so the server cannot fire trigger {description}; send an RPC to the owner and call SetTrigger there");
            }

            Animator.SetTrigger(hash);
            NetworkObject networkObject = NetworkObject;
            if (networkObject == null || networkObject.Client == null || networkObject.Server != null || (networkState != null && networkState.OwnerSending))
            {
                EnsureShape();
                State.Triggers[index] = unchecked((byte)(State.Triggers[index] + 1));
            }
        }

        private int HashOf(string name, AnimatorParameterKind kind)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            EnsureLayout();
            int hash = Animator.StringToHash(name);
            if (!parameterKinds.TryGetValue(hash, out AnimatorParameterKind actual))
            {
                throw new ArgumentException($"{this.name}: the Animator has no parameter {name}", nameof(name));
            }

            if (actual != kind)
            {
                throw new ArgumentException($"{this.name}: parameter {name} is a {actual} parameter, not a {kind} parameter", nameof(name));
            }

            return hash;
        }

        private void OnStateReceived(AnimatorState previous)
        {
            if (!CanApply())
            {
                return;
            }

            ApplyParameters();
            Animator target = Animator;
            for (int index = 0; index < triggerHashes.Count && index < previous.Triggers.Count; index++)
            {
                int steps = unchecked((byte)(State.Triggers[index] - previous.Triggers[index]));
                for (int step = 0; step < steps; step++)
                {
                    target.SetTrigger(triggerHashes[index]);
                }
            }

            AnimatorTimeline described = timelinePlayer?.Timeline;
            if (described == null)
            {
                return;
            }

            for (int layer = 0; layer < layerCount && layer < State.LayerStates.Count; layer++)
            {
                if (!described.HasLayer(layer))
                {
                    continue;
                }

                int value = State.LayerStates[layer];
                byte starts = ValueAt(State.LayerStarts, layer);
                if (value == ValueAt(previous.LayerStates, layer) && starts == ValueAt(previous.LayerStarts, layer))
                {
                    continue;
                }

                if (value == 0)
                {
                    continue;
                }

                if (described.TryFind(unchecked((uint)value), out TimelineState state))
                {
                    PlayOnAnimator(state);
                }
                else
                {
                    ReportUnknownTimelineState(value);
                }
            }
        }

        private void ApplySpawnStates()
        {
            spawnStatesPending = false;
            Animator target = Animator;
            AnimatorTimeline described = timelinePlayer?.Timeline;
            for (int layer = 0; layer < layerCount && layer < State.LayerStates.Count; layer++)
            {
                int value = State.LayerStates[layer];
                if (value == 0)
                {
                    continue;
                }

                if (described == null || !described.HasLayer(layer))
                {
                    target.Play(value, layer, 0f);
                }
                else if (described.TryFind(unchecked((uint)value), out TimelineState state))
                {
                    target.Play(Animator.StringToHash(state.Path), layer, 0f);
                }
            }
        }

        private void ReportUnknownTimelineState(int value)
        {
            if (timelineStateReported)
            {
                return;
            }

            timelineStateReported = true;
            Debug.LogError($"Fomoxa: {name} received animator timeline state 0x{unchecked((uint)value):X8}, but its Timeline has no state with that hash; the timelines differ between server and client, so the state is not applied");
        }

        private void PlayOnAnimator(TimelineState state)
        {
            int hash = Animator.StringToHash(state.Path);
            if (state.Fade > 0f)
            {
                Animator.CrossFadeInFixedTime(hash, state.Fade, state.Layer);
            }
            else
            {
                Animator.Play(hash, state.Layer, 0f);
            }
        }

        private static T ValueAt<T>(List<T> values, int index) => index < values.Count ? values[index] : default;

        private bool CanApply()
        {
            NetworkObject networkObject = NetworkObject;
            if (networkObject == null || (networkObject.Server != null && (networkState == null || !networkState.OwnerDriven)))
            {
                return false;
            }

            if (State.Layout == 0)
            {
                return false;
            }

            if (State.Layout == layout)
            {
                return true;
            }

            if (!layoutReported)
            {
                layoutReported = true;
                Debug.LogError($"Fomoxa: {name} received Animator state with layout 0x{State.Layout:X8}, but its Animator has layout 0x{layout:X8}; the Animator controllers differ between server and client, so the state is not applied");
            }

            return false;
        }

        private void ApplyParameters()
        {
            Animator target = Animator;
            target.speed = State.Speed;
            for (int index = 0; index < floatHashes.Count; index++)
            {
                target.SetFloat(floatHashes[index], State.Floats[index]);
            }

            for (int index = 0; index < intHashes.Count; index++)
            {
                target.SetInteger(intHashes[index], State.Ints[index]);
            }

            for (int index = 0; index < boolHashes.Count; index++)
            {
                target.SetBool(boolHashes[index], State.Bools[index]);
            }

            for (int layer = 1; layer < layerCount; layer++)
            {
                target.SetLayerWeight(layer, State.LayerWeights[layer - 1]);
            }
        }

        private void EnsureLayout()
        {
            if (layoutRead)
            {
                return;
            }

            layoutRead = true;
            Animator target = Animator;
            if (!target.isInitialized)
            {
                target.Rebind();
            }

            var description = new StringBuilder();
            foreach (AnimatorControllerParameter parameter in target.parameters)
            {
                parameterKinds[parameter.nameHash] = KindOf(parameter.type);
                switch (parameter.type)
                {
                    case AnimatorControllerParameterType.Float:
                        AnimatorLayoutHash.Append(description, parameter.name, AnimatorParameterKind.Float);
                        floatHashes.Add(parameter.nameHash);
                        State.Floats.Add(0f);
                        break;
                    case AnimatorControllerParameterType.Int:
                        AnimatorLayoutHash.Append(description, parameter.name, AnimatorParameterKind.Integer);
                        intHashes.Add(parameter.nameHash);
                        State.Ints.Add(0);
                        break;
                    case AnimatorControllerParameterType.Bool:
                        AnimatorLayoutHash.Append(description, parameter.name, AnimatorParameterKind.Bool);
                        boolHashes.Add(parameter.nameHash);
                        State.Bools.Add(false);
                        break;
                    default:
                        AnimatorLayoutHash.Append(description, parameter.name, AnimatorParameterKind.Trigger);
                        triggerIndexes[parameter.nameHash] = triggerHashes.Count;
                        triggerHashes.Add(parameter.nameHash);
                        State.Triggers.Add(0);
                        break;
                }
            }

            layerCount = target.layerCount;
            for (int layer = 0; layer < layerCount; layer++)
            {
                State.LayerStates.Add(0);
                State.LayerStarts.Add(0);
                if (layer > 0)
                {
                    State.LayerWeights.Add(0f);
                }
            }

            layout = AnimatorLayoutHash.Finish(description, layerCount);
            State.Layout = layout;
        }

        private static AnimatorParameterKind KindOf(AnimatorControllerParameterType type)
        {
            switch (type)
            {
                case AnimatorControllerParameterType.Float:
                    return AnimatorParameterKind.Float;
                case AnimatorControllerParameterType.Int:
                    return AnimatorParameterKind.Integer;
                case AnimatorControllerParameterType.Bool:
                    return AnimatorParameterKind.Bool;
                default:
                    return AnimatorParameterKind.Trigger;
            }
        }

        private AnimatorStateFilter CoreStateFilter => coreStateFilter ??= FilterOwnerState;

        private bool FilterOwnerState(AnimatorState accepted, AnimatorState incoming)
        {
            if (incoming.Layout != layout)
            {
                if (!ownerLayoutReported)
                {
                    ownerLayoutReported = true;
                    Debug.LogError($"Fomoxa: {name} received Animator state with layout 0x{incoming.Layout:X8} from its owner, but its Animator has layout 0x{layout:X8}; the Animator controllers differ between the owner and the server, so the owner's state is dropped");
                }

                return false;
            }

            AnimatorStateFilter filter = OwnerStateFilter;
            return filter == null || filter(accepted, incoming);
        }

        private void EnsureShape()
        {
            State.Layout = layout;
            Resize(State.Floats, floatHashes.Count, 0f);
            Resize(State.Ints, intHashes.Count, 0);
            Resize(State.Bools, boolHashes.Count, false);
            Resize(State.Triggers, triggerHashes.Count, (byte)0);
            Resize(State.LayerWeights, Math.Max(0, layerCount - 1), 0f);
            Resize(State.LayerStates, layerCount, 0);
            Resize(State.LayerStarts, layerCount, (byte)0);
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

        private float Round(float value) => floatStep > 0 ? Mathf.Round(value / floatStep) * floatStep : value;
    }
}
