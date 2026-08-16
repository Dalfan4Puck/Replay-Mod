using UnityEngine;
using Unity.Netcode;

namespace PuckReplayMod
{
    internal static class ReplayPoseCapture
    {
        public static ReplayCapturedPose Capture(SynchronizedObject synchronizedObject, Transform transform, Rigidbody rigidbody)
        {
            if (synchronizedObject != null)
            {
                SynchronizedObjectPose pose = synchronizedObject.GetPose();
                bool isNetworkClient = NetworkManager.Singleton != null && !NetworkManager.Singleton.IsServer;
                Vector3 linearVelocity = isNetworkClient ? synchronizedObject.PredictedLinearVelocity : pose.LinearVelocity;
                Vector3 angularVelocity = isNetworkClient ? synchronizedObject.PredictedAngularVelocity : pose.AngularVelocity;
                return new ReplayCapturedPose(pose.Position, pose.Rotation, linearVelocity, angularVelocity);
            }

            return new ReplayCapturedPose(
                transform != null ? transform.position : Vector3.zero,
                transform != null ? transform.rotation : Quaternion.identity,
                rigidbody != null ? rigidbody.linearVelocity : Vector3.zero,
                rigidbody != null ? rigidbody.angularVelocity : Vector3.zero);
        }
    }

    internal struct ReplayCapturedPose
    {
        public ReplayCapturedPose(Vector3 position, Quaternion rotation, Vector3 linearVelocity, Vector3 angularVelocity)
        {
            this.Position = position;
            this.Rotation = rotation;
            this.LinearVelocity = linearVelocity;
            this.AngularVelocity = angularVelocity;
        }

        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 LinearVelocity;
        public Vector3 AngularVelocity;
    }
}
