using UnityEngine;

namespace PuckReplayMod
{
    internal sealed class ReplayBodyPoseFrame
    {
        public ulong OwnerClientId;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 LinearVelocity;
        public Vector3 AngularVelocity;
        public float Stamina;
        public float Speed;
        public bool IsSprinting;
        public bool IsSliding;
        public bool IsStopping;
        public bool IsExtendedLeft;
        public bool IsExtendedRight;
        public bool HasFallen;
        public bool HasBodyState = true;
        public bool HasLegPads;
        public byte LeftPadState;
        public byte RightPadState;
        public Vector3 LeftPadLocalPosition;
        public Quaternion LeftPadLocalRotation;
        public Vector3 RightPadLocalPosition;
        public Quaternion RightPadLocalRotation;
        public bool IsHybridLeft;
        public bool IsHybridRight;
    }

    internal sealed class ReplayStickPoseFrame
    {
        public ulong OwnerClientId;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 LinearVelocity;
        public Vector3 AngularVelocity;
    }

    internal sealed class ReplayPuckPoseFrame
    {
        public ulong NetworkObjectId;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 LinearVelocity;
        public Vector3 AngularVelocity;
    }

    internal sealed class ReplayInputFrame
    {
        public ulong OwnerClientId;
        public Vector2 LookAngleInput;
        public sbyte BladeAngleInput;
        public bool TrackInput;
        public bool LookInput;
        public Vector2 MoveInput;
    }
}
