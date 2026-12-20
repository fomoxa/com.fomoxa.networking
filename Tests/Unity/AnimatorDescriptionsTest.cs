using System;
using Fomoxa.Networking;
using Fomoxa.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class AnimatorDescriptionsTest
    {
        [Test]
        public void ATimelineThatMatchesTheControllerHasNoMismatch()
        {
            Assert.IsEmpty(AnimatorDescriptions.Compare(Controller(), Matching()));
        }

        [Test]
        public void EveryMismatchIsOneLineWithTheControllerAndTheDescriptionValues()
        {
            var timeline = new AnimatorTimeline();
            timeline.AddState("Base.Run", 0.9f, loop: false);
            timeline.AddState("Base.Attack", 0.25f, loop: false);
            timeline.AddEvent("Base.Attack", 0.6f, "Hit");
            timeline.AddEvent("Base.Attack", 0.9f, "Recover");
            timeline.AddState("Base.Missing", 1f, loop: true);
            timeline.AddState("Upper.Wave", 1f, loop: true, layer: 1);
            timeline.AddState("Base.Combat.Block", 0.4f, loop: true);

            CollectionAssert.AreEqual(
                new[]
                {
                    "Base.Run.Length: controller 1, description 0.9",
                    "Base.Run.Loop: controller true, description false",
                    "Base.Attack.Event(Hit): controller 0.5, description 0.6",
                    "Base.Attack.Event(Recover): controller none, description 0.9",
                    "Base.Missing: controller none, description state",
                    "Upper.Wave: controller none, description state",
                    "Base.Combat.Block.Length: controller 0.5, description 0.4",
                },
                AnimatorDescriptions.Compare(Controller(), timeline));
        }

        [Test]
        public void ABlendTreeStateIsOnlyCheckedForExistence()
        {
            AnimatorController controller = Controller();
            controller.layers[0].stateMachine.AddState("Blend").motion = new BlendTree();
            var timeline = new AnimatorTimeline();
            timeline.AddState("Base.Blend", 3f, loop: false);
            timeline.AddEvent("Base.Blend", 0.5f, "Step");

            Assert.IsEmpty(AnimatorDescriptions.Compare(controller, timeline));
        }

        [Test]
        public void NullArgumentsThrow()
        {
            Assert.Throws<ArgumentNullException>(() => AnimatorDescriptions.Compare(null, new AnimatorTimeline()));
            Assert.Throws<ArgumentNullException>(() => AnimatorDescriptions.Compare(Controller(), null));
        }

        private static AnimatorTimeline Matching()
        {
            var timeline = new AnimatorTimeline();
            timeline.AddState("Base.Run", 1f, loop: true);
            timeline.AddState("Base.Attack", 0.25f, loop: false);
            timeline.AddEvent("Base.Attack", 0.5f, "Hit");
            timeline.AddState("Base.Combat.Block", 0.5f, loop: true);
            return timeline;
        }

        private static AnimatorController Controller()
        {
            var controller = new AnimatorController();
            controller.AddLayer("Base");
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            machine.AddState("Run").motion = Clip(1f, loop: true);
            AnimationClip attack = Clip(0.5f, loop: false);
            AnimationUtility.SetAnimationEvents(attack, new[] { new AnimationEvent { functionName = "Hit", time = 0.25f }, new AnimationEvent { functionName = "Footstep", time = 0.1f } });
            UnityEditor.Animations.AnimatorState attackState = machine.AddState("Attack");
            attackState.motion = attack;
            attackState.speed = 2f;
            AnimatorStateMachine combat = machine.AddStateMachine("Combat");
            combat.AddState("Block").motion = Clip(0.5f, loop: true);
            return controller;
        }

        private static AnimationClip Clip(float length, bool loop)
        {
            var clip = new AnimationClip();
            clip.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0f, 0f, length, 1f));
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            return clip;
        }
    }
}
