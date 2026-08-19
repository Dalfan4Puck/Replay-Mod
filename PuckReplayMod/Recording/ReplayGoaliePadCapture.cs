using System;
using System.Collections.Generic;
using System.Reflection;
using DG.Tweening;
using HarmonyLib;
using UnityEngine;

namespace PuckReplayMod
{
    internal static class ReplayGoaliePadCapture
    {
        private const byte PadStateIdle = 0;
        private const byte PadStateButterfly = 1;
        private const byte PadStateButterflyExtended = 2;

        private static readonly FieldInfo PadLocalPositionField = AccessTools.Field(typeof(PlayerLegPad), "localPosition");
        private static readonly FieldInfo PadLocalRotationField = AccessTools.Field(typeof(PlayerLegPad), "localRotation");
        private static readonly FieldInfo PadLocalYPositionField = AccessTools.Field(typeof(PlayerLegPad), "localYPosition");
        private static readonly FieldInfo PadStateField = AccessTools.Field(typeof(PlayerLegPad), "state");
        private static readonly FieldInfo PadPositionTweenField = AccessTools.Field(typeof(PlayerLegPad), "localPositionTween");
        private static readonly FieldInfo PadRotationTweenField = AccessTools.Field(typeof(PlayerLegPad), "localRotationTween");

        private static readonly Dictionary<int, PadOverride> ActiveOverrides = new Dictionary<int, PadOverride>();

        private static bool hybridLookupResolved;
        private static MethodInfo hybridGetBitsMethod;

        public static void CaptureInto(PlayerBody playerBody, PlayerBodyTransformPayload payload)
        {
            if (payload == null)
            {
                return;
            }

            payload.HasLegPads = false;
            payload.IsHybridLeft = false;
            payload.IsHybridRight = false;
            if (playerBody == null)
            {
                return;
            }

            TryReadHybridBits(playerBody, out bool hybridLeft, out bool hybridRight);
            PlayerMesh mesh = playerBody.PlayerMesh;
            if (mesh == null || mesh.PlayerLegPadLeft == null || mesh.PlayerLegPadRight == null)
            {
                payload.IsHybridLeft = hybridLeft;
                payload.IsHybridRight = hybridRight;
                payload.HasLegPads = hybridLeft || hybridRight;
                return;
            }

            byte leftState = ToPadStateByte(mesh.PlayerLegPadLeft.State);
            byte rightState = ToPadStateByte(mesh.PlayerLegPadRight.State);
            if (!hybridLeft && !hybridRight && playerBody.IsSliding.Value)
            {
                hybridLeft = leftState == PadStateIdle;
                hybridRight = rightState == PadStateIdle;
            }

            payload.HasLegPads = true;
            payload.LeftPadState = leftState;
            payload.RightPadState = rightState;
            payload.LeftPadLocalPosition = Vector3Dto.From(ReadPadLocalPosition(mesh.PlayerLegPadLeft));
            payload.LeftPadLocalRotation = QuaternionDto.From(ReadPadLocalRotation(mesh.PlayerLegPadLeft));
            payload.RightPadLocalPosition = Vector3Dto.From(ReadPadLocalPosition(mesh.PlayerLegPadRight));
            payload.RightPadLocalRotation = QuaternionDto.From(ReadPadLocalRotation(mesh.PlayerLegPadRight));
            payload.IsHybridLeft = hybridLeft;
            payload.IsHybridRight = hybridRight;
        }

        public static void CopyToPose(PlayerBodyTransformPayload body, ReplayBodyPoseFrame pose)
        {
            if (body == null || pose == null)
            {
                return;
            }

            pose.HasLegPads = body.HasLegPads;
            pose.LeftPadState = body.LeftPadState;
            pose.RightPadState = body.RightPadState;
            pose.LeftPadLocalPosition = ToVector3(body.LeftPadLocalPosition);
            pose.LeftPadLocalRotation = ToQuaternion(body.LeftPadLocalRotation);
            pose.RightPadLocalPosition = ToVector3(body.RightPadLocalPosition);
            pose.RightPadLocalRotation = ToQuaternion(body.RightPadLocalRotation);
            pose.IsHybridLeft = body.IsHybridLeft;
            pose.IsHybridRight = body.IsHybridRight;
        }

        public static void Apply(Player player, ReplayBodyPoseFrame move)
        {
            if (player == null || player.PlayerBody == null || move == null || !move.HasLegPads)
            {
                ClearPlayer(player);
                return;
            }

            ApplyPose(
                player,
                move.LeftPadState,
                move.RightPadState,
                move.LeftPadLocalPosition,
                move.LeftPadLocalRotation,
                move.RightPadLocalPosition,
                move.RightPadLocalRotation);
        }

        public static void ApplyInterpolated(Player player, ReplayBodyPoseFrame currentMove, ReplayBodyPoseFrame nextMove, float fraction)
        {
            if (player == null || currentMove == null)
            {
                return;
            }

            if (nextMove == null || !currentMove.HasLegPads || !nextMove.HasLegPads)
            {
                Apply(player, currentMove);
                return;
            }

            float t = Mathf.Clamp01(fraction);
            ApplyPose(
                player,
                t < 0.5f ? currentMove.LeftPadState : nextMove.LeftPadState,
                t < 0.5f ? currentMove.RightPadState : nextMove.RightPadState,
                Vector3.Lerp(currentMove.LeftPadLocalPosition, nextMove.LeftPadLocalPosition, t),
                Quaternion.Slerp(currentMove.LeftPadLocalRotation, nextMove.LeftPadLocalRotation, t),
                Vector3.Lerp(currentMove.RightPadLocalPosition, nextMove.RightPadLocalPosition, t),
                Quaternion.Slerp(currentMove.RightPadLocalRotation, nextMove.RightPadLocalRotation, t));
        }

        public static void ApplyFromExtended(
            Player player,
            bool hasFallen,
            bool hasLegPads,
            byte leftPadState,
            byte rightPadState,
            Vector3 leftPadLocalPosition,
            Quaternion leftPadLocalRotation,
            Vector3 rightPadLocalPosition,
            Quaternion rightPadLocalRotation)
        {
            if (player == null || player.PlayerBody == null)
            {
                return;
            }

            player.PlayerBody.HasFallen.Value = hasFallen;
            if (!hasLegPads)
            {
                ClearPlayer(player);
                return;
            }

            ApplyPose(
                player,
                leftPadState,
                rightPadState,
                leftPadLocalPosition,
                leftPadLocalRotation,
                rightPadLocalPosition,
                rightPadLocalRotation);
        }

        public static void ClearPlayer(Player player)
        {
            if (player == null || player.PlayerBody == null || player.PlayerBody.PlayerMesh == null)
            {
                return;
            }

            Unregister(player.PlayerBody.PlayerMesh.PlayerLegPadLeft);
            Unregister(player.PlayerBody.PlayerMesh.PlayerLegPadRight);
        }

        public static void ClearAll()
        {
            ActiveOverrides.Clear();
        }

        public static void TryOverrideUpdate(PlayerLegPad pad)
        {
            if (pad == null)
            {
                return;
            }

            if (!ReplayInputBlocker.IsPlaybackActive())
            {
                if (ActiveOverrides.Count > 0)
                {
                    ActiveOverrides.Clear();
                }

                return;
            }

            PadOverride pose;
            if (!ActiveOverrides.TryGetValue(pad.GetInstanceID(), out pose))
            {
                return;
            }

            WritePadPose(pad, pose.LocalPosition, pose.LocalRotation, pose.State);
        }

        private static void ApplyPose(
            Player player,
            byte leftPadState,
            byte rightPadState,
            Vector3 leftPadLocalPosition,
            Quaternion leftPadLocalRotation,
            Vector3 rightPadLocalPosition,
            Quaternion rightPadLocalRotation)
        {
            PlayerBody body = player.PlayerBody;
            PlayerMesh mesh = body.PlayerMesh;
            if (mesh == null)
            {
                return;
            }

            mesh.SetLegsPadsActive(player.Role == PlayerRole.Goalie);
            Register(mesh.PlayerLegPadLeft, leftPadLocalPosition, leftPadLocalRotation, leftPadState);
            Register(mesh.PlayerLegPadRight, rightPadLocalPosition, rightPadLocalRotation, rightPadState);
            WritePadPose(mesh.PlayerLegPadLeft, leftPadLocalPosition, leftPadLocalRotation, leftPadState);
            WritePadPose(mesh.PlayerLegPadRight, rightPadLocalPosition, rightPadLocalRotation, rightPadState);
        }

        private static void Register(PlayerLegPad pad, Vector3 localPosition, Quaternion localRotation, byte state)
        {
            if (pad == null)
            {
                return;
            }

            ActiveOverrides[pad.GetInstanceID()] = new PadOverride
            {
                LocalPosition = localPosition,
                LocalRotation = localRotation,
                State = state
            };
        }

        private static void Unregister(PlayerLegPad pad)
        {
            if (pad != null)
            {
                ActiveOverrides.Remove(pad.GetInstanceID());
            }
        }

        private static Vector3 ReadPadLocalPosition(PlayerLegPad pad)
        {
            if (pad == null)
            {
                return Vector3.zero;
            }

            if (PadLocalPositionField != null)
            {
                object value = PadLocalPositionField.GetValue(pad);
                if (value is Vector3)
                {
                    return (Vector3)value;
                }
            }

            return pad.transform.localPosition;
        }

        private static Quaternion ReadPadLocalRotation(PlayerLegPad pad)
        {
            if (pad == null)
            {
                return Quaternion.identity;
            }

            if (PadLocalRotationField != null)
            {
                object value = PadLocalRotationField.GetValue(pad);
                if (value is Quaternion)
                {
                    return (Quaternion)value;
                }
            }

            return pad.transform.localRotation;
        }

        private static void WritePadPose(PlayerLegPad pad, Vector3 localPosition, Quaternion localRotation, byte state)
        {
            if (pad == null)
            {
                return;
            }

            KillTween(PadPositionTweenField, pad);
            KillTween(PadRotationTweenField, pad);
            if (PadStateField != null)
            {
                PadStateField.SetValue(pad, (PlayerLegPadState)state);
            }

            if (PadLocalPositionField != null)
            {
                PadLocalPositionField.SetValue(pad, localPosition);
            }

            if (PadLocalRotationField != null)
            {
                PadLocalRotationField.SetValue(pad, localRotation);
            }

            float localY = localPosition.y;
            if (PadLocalYPositionField != null)
            {
                object value = PadLocalYPositionField.GetValue(pad);
                if (value is float)
                {
                    localY = (float)value;
                }
            }

            pad.transform.localPosition = new Vector3(localPosition.x, localY, localPosition.z);
            pad.transform.localRotation = localRotation;
        }

        private static void KillTween(FieldInfo field, PlayerLegPad pad)
        {
            if (field == null)
            {
                return;
            }

            Tween tween = field.GetValue(pad) as Tween;
            if (tween != null)
            {
                tween.Kill();
            }
        }

        private static byte ToPadStateByte(PlayerLegPadState state)
        {
            if (state == PlayerLegPadState.ButterflyExtended)
            {
                return PadStateButterflyExtended;
            }

            if (state == PlayerLegPadState.Butterfly)
            {
                return PadStateButterfly;
            }

            return PadStateIdle;
        }

        private static void TryReadHybridBits(PlayerBody playerBody, out bool hybridLeft, out bool hybridRight)
        {
            hybridLeft = false;
            hybridRight = false;
            ResolveHybridApi();
            if (hybridGetBitsMethod == null || playerBody == null)
            {
                return;
            }

            object[] args = new object[] { playerBody, false, false };
            try
            {
                hybridGetBitsMethod.Invoke(null, args);
                hybridLeft = args[1] is bool && (bool)args[1];
                hybridRight = args[2] is bool && (bool)args[2];
            }
            catch (Exception)
            {
            }
        }

        private static void ResolveHybridApi()
        {
            if (hybridLookupResolved)
            {
                return;
            }

            hybridLookupResolved = true;
            Type hybridType = FindType("CompetitivePuckTweaks.src.GoalieHybridStance");
            if (hybridType == null)
            {
                return;
            }

            hybridGetBitsMethod = hybridType.GetMethod(
                "GetMirroredOrServerStanceBits",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new Type[] { typeof(PlayerBody), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType() },
                null);
            if (hybridGetBitsMethod == null)
            {
                hybridGetBitsMethod = hybridType.GetMethod(
                    "GetStanceBits",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new Type[] { typeof(PlayerBody), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType() },
                    null);
            }

        }

        private static Type FindType(string fullName)
        {
            Type type = Type.GetType(fullName + ", CompTweaksUnlimited");
            if (type != null)
            {
                return type;
            }

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                type = assemblies[i].GetType(fullName);
                if (type != null)
                {
                    return type;
                }
            }

            return null;
        }

        private static Vector3 ToVector3(Vector3Dto value)
        {
            return value == null ? Vector3.zero : new Vector3(value.X, value.Y, value.Z);
        }

        private static Quaternion ToQuaternion(QuaternionDto value)
        {
            return value == null ? Quaternion.identity : new Quaternion(value.X, value.Y, value.Z, value.W);
        }

        private struct PadOverride
        {
            public Vector3 LocalPosition;
            public Quaternion LocalRotation;
            public byte State;
        }
    }
}
