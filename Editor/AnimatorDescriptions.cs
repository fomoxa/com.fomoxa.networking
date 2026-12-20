using System;
using System.Collections.Generic;
using System.Globalization;
using Fomoxa.Networking;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Fomoxa.Unity.Editor
{
    public static class AnimatorDescriptions
    {
        private const float Tolerance = 0.001f;
        private const string Present = "state";
        private const string Absent = "none";

        public static IReadOnlyList<string> Compare(AnimatorController controller, AnimatorTimeline timeline)
        {
            if (controller == null)
            {
                throw new ArgumentNullException(nameof(controller));
            }

            if (timeline == null)
            {
                throw new ArgumentNullException(nameof(timeline));
            }

            var lines = new List<string>();
            AnimatorControllerLayer[] layers = controller.layers;
            foreach (TimelineState described in timeline.States)
            {
                UnityEditor.Animations.AnimatorState state = described.Layer < layers.Length ? Find(layers[described.Layer], described.Path) : null;
                if (state == null)
                {
                    lines.Add(Line(described.Path, Absent, Present));
                    continue;
                }

                if (!(state.motion is AnimationClip clip) || state.speedParameterActive)
                {
                    continue;
                }

                float stateSpeed = Mathf.Abs(state.speed);
                if (stateSpeed > 0f)
                {
                    Number(lines, described.Path + ".Length", clip.length / stateSpeed, described.Length);
                }

                bool loop = AnimationUtility.GetAnimationClipSettings(clip).loopTime;
                if (loop != described.Loop)
                {
                    lines.Add(Line(described.Path + ".Loop", Format(loop), Format(described.Loop)));
                }

                CompareEvents(lines, described, clip);
            }

            return lines;
        }

        private static void CompareEvents(List<string> lines, TimelineState described, AnimationClip clip)
        {
            AnimationEvent[] events = AnimationUtility.GetAnimationEvents(clip);
            var used = new bool[events.Length];
            foreach (TimelineEvent expected in described.Events)
            {
                string path = $"{described.Path}.Event({expected.Name})";
                int closest = -1;
                float closestTime = 0f;
                for (int index = 0; index < events.Length; index++)
                {
                    if (used[index] || events[index].functionName != expected.Name)
                    {
                        continue;
                    }

                    float time = clip.length > 0f ? events[index].time / clip.length : 0f;
                    if (closest < 0 || Mathf.Abs(time - expected.Time) < Mathf.Abs(closestTime - expected.Time))
                    {
                        closest = index;
                        closestTime = time;
                    }
                }

                if (closest < 0)
                {
                    lines.Add(Line(path, Absent, Format(expected.Time)));
                    continue;
                }

                used[closest] = true;
                Number(lines, path, closestTime, expected.Time);
            }
        }

        private static UnityEditor.Animations.AnimatorState Find(AnimatorControllerLayer layer, string path)
        {
            AnimatorStateMachine machine = layer.stateMachine;
            if (machine == null || !path.StartsWith(layer.name + ".", StringComparison.Ordinal))
            {
                return null;
            }

            return Find(machine, layer.name, path);
        }

        private static UnityEditor.Animations.AnimatorState Find(AnimatorStateMachine machine, string prefix, string path)
        {
            foreach (ChildAnimatorState child in machine.states)
            {
                if (prefix + "." + child.state.name == path)
                {
                    return child.state;
                }
            }

            foreach (ChildAnimatorStateMachine child in machine.stateMachines)
            {
                string childPrefix = prefix + "." + child.stateMachine.name;
                if (path.StartsWith(childPrefix + ".", StringComparison.Ordinal))
                {
                    UnityEditor.Animations.AnimatorState found = Find(child.stateMachine, childPrefix, path);
                    if (found != null)
                    {
                        return found;
                    }
                }
            }

            return null;
        }

        private static void Number(List<string> lines, string path, float actual, float expected)
        {
            if (Mathf.Abs(actual - expected) > Tolerance)
            {
                lines.Add(Line(path, Format(actual), Format(expected)));
            }
        }

        private static string Line(string path, string controller, string description) => $"{path}: controller {controller}, description {description}";

        private static string Format(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static string Format(bool value) => value ? "true" : "false";
    }
}
