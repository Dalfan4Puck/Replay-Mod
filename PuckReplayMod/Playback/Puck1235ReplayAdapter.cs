using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PuckReplayMod
{
    internal sealed class Puck1235ReplayAdapter
    {
        private static readonly FieldInfo TickField = AccessTools.Field(typeof(ReplayPlayback), "tick");
        private static readonly FieldInfo RecordingField = AccessTools.Field(typeof(ReplayPlayback), "recording");
        private static readonly FieldInfo EventIndexField = AccessTools.Field(typeof(ReplayPlayback), "eventIndex");
        private static readonly FieldInfo BindingsField = AccessTools.Field(typeof(ReplayPlayback), "bindings");
        private static readonly FieldInfo PuckMapField = AccessTools.Field(typeof(ReplayPlayback), "pucksByRecordedNetworkObjectId");
        private static readonly MethodInfo ApplyEventsMethod = AccessTools.Method(typeof(ReplayPlayback), "Server_ApplyEvents");
        private static readonly MethodInfo ApplyStateSamplesMethod = AccessTools.Method(typeof(ReplayPlayback), "Server_ApplyStateSamples");
        private static readonly MethodInfo DrivePosesMethod = AccessTools.Method(typeof(ReplayPlayback), "Server_DrivePoses");

        private readonly Dictionary<ulong, BodyTracks> bodyTracks = new Dictionary<ulong, BodyTracks>();
        private readonly List<BodyTracks> allBodyTracks = new List<BodyTracks>();
        private readonly Dictionary<ulong, ReplayTrack<ReplayPoseSample>> stickTracks = new Dictionary<ulong, ReplayTrack<ReplayPoseSample>>();
        private readonly Dictionary<ulong, ReplayTrack<ReplayPoseSample>> puckTracks = new Dictionary<ulong, ReplayTrack<ReplayPoseSample>>();
        private ReplayRecording recording;

        public static bool IsCompatible
        {
            get
            {
                return TickField != null &&
                    RecordingField != null &&
                    EventIndexField != null &&
                    BindingsField != null &&
                    PuckMapField != null &&
                    ApplyEventsMethod != null &&
                    ApplyStateSamplesMethod != null &&
                    DrivePosesMethod != null;
            }
        }

        public static string CompatibilityError
        {
            get
            {
                if (IsCompatible)
                {
                    return null;
                }

                List<string> missing = new List<string>();
                AddMissing(missing, TickField, "ReplayPlayback.tick");
                AddMissing(missing, RecordingField, "ReplayPlayback.recording");
                AddMissing(missing, EventIndexField, "ReplayPlayback.eventIndex");
                AddMissing(missing, BindingsField, "ReplayPlayback.bindings");
                AddMissing(missing, PuckMapField, "ReplayPlayback.pucksByRecordedNetworkObjectId");
                AddMissing(missing, ApplyEventsMethod, "ReplayPlayback.Server_ApplyEvents");
                AddMissing(missing, ApplyStateSamplesMethod, "ReplayPlayback.Server_ApplyStateSamples");
                AddMissing(missing, DrivePosesMethod, "ReplayPlayback.Server_DrivePoses");
                return string.Join(", ", missing.ToArray());
            }
        }

        public int LastTick
        {
            get { return this.recording != null ? Math.Max(0, this.recording.LastTick) : 0; }
        }

        public ReplayRecording Build(SortedList<int, List<ValueTuple<string, object>>> eventMap, int totalTicks)
        {
            this.recording = new ReplayRecording();
            this.bodyTracks.Clear();
            this.allBodyTracks.Clear();
            this.stickTracks.Clear();
            this.puckTracks.Clear();
            this.Append(eventMap, totalTicks);
            return this.recording;
        }

        public void Append(SortedList<int, List<ValueTuple<string, object>>> eventMap, int totalTicks)
        {
            if (this.recording == null)
            {
                this.recording = new ReplayRecording();
            }

            if (eventMap != null)
            {
                foreach (KeyValuePair<int, List<ValueTuple<string, object>>> entry in eventMap)
                {
                    List<ValueTuple<string, object>> events = entry.Value;
                    if (events == null)
                    {
                        continue;
                    }

                    for (int i = 0; i < events.Count; i++)
                    {
                        this.AppendEvent(entry.Key, events[i].Item1, events[i].Item2);
                    }
                }
            }

            int requiredTickCount = Math.Max(1, totalTicks + 1);
            if (eventMap != null && eventMap.Count > 0)
            {
                requiredTickCount = Math.Max(requiredTickCount, eventMap.Keys[eventMap.Count - 1] + 1);
            }

            this.recording.TickCount = Math.Max(this.recording.TickCount, requiredTickCount);
        }

        public bool Start(ReplayPlayback player, int fromTick)
        {
            if (!IsCompatible || player == null || this.recording == null || this.recording.TickCount <= 0)
            {
                return false;
            }

            int startTick = Mathf.Clamp(fromTick, 0, this.recording.LastTick);
            player.Server_StartReplay(this.recording, startTick);
            if (player.IsReplaying)
            {
                this.ApplyExtendedBodyAndInputState(startTick);
            }

            return player.IsReplaying;
        }

        public int GetTick(ReplayPlayback player)
        {
            if (player == null || TickField == null)
            {
                return 0;
            }

            object value = TickField.GetValue(player);
            return value is int ? (int)value : 0;
        }

        public void SetTick(ReplayPlayback player, int tick)
        {
            if (player != null && TickField != null)
            {
                TickField.SetValue(player, Mathf.Clamp(tick, 0, this.LastTick));
            }
        }

        public bool ApplyTick(ReplayPlayback player, int tick)
        {
            if (!IsCompatible || player == null || !player.IsReplaying)
            {
                return false;
            }

            try
            {
                this.SetTick(player, tick);
                ApplyEventsMethod.Invoke(player, null);
                ApplyStateSamplesMethod.Invoke(player, null);
                DrivePosesMethod.Invoke(player, null);
                this.ApplyExtendedBodyAndInputState(tick);
                return true;
            }
            catch (TargetInvocationException exception)
            {
                Exception inner = exception.InnerException ?? exception;
                ReplayModLog.Warning("B1235 replay tick failed: " + inner.Message);
                return false;
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("B1235 replay tick failed: " + exception.Message);
                return false;
            }
        }

        public bool DriveInterpolatedPoses(ReplayPlayback player, int currentTick, float fraction)
        {
            if (!IsCompatible || player == null || !player.IsReplaying || BindingsField == null)
            {
                return false;
            }

            ReplayBindings bindings = BindingsField.GetValue(player) as ReplayBindings;
            if (bindings == null)
            {
                return false;
            }

            int fromTick = Mathf.Clamp(currentTick, 0, this.LastTick);
            int toTick = Math.Min(fromTick + 1, this.LastTick);
            float interpolation = toTick > fromTick ? Mathf.Clamp01(fraction) : 0f;
            List<ReplayPoseBinding> poseBindings = bindings.PoseBindings;
            for (int i = 0; i < poseBindings.Count; i++)
            {
                ReplayPoseBinding binding = poseBindings[i];
                if (binding.SynchronizedObject == null || binding.Track == null)
                {
                    continue;
                }

                ReplayPoseSample fromPose;
                if (!binding.Track.TryGetAtOrBefore(fromTick, out fromPose))
                {
                    continue;
                }

                ReplayPoseSample toPose;
                if (!binding.Track.TryGetAtOrBefore(toTick, out toPose))
                {
                    toPose = fromPose;
                }

                binding.SynchronizedObject.SetDrivenPose(InterpolatePose(fromPose, toPose, interpolation));
            }

            this.ApplyInterpolatedPadPoses(fromTick, toTick, interpolation);
            return true;
        }

        public Puck GetReplayPuck(ReplayPlayback player, ulong recordedNetworkObjectId)
        {
            if (player == null || PuckMapField == null)
            {
                return null;
            }

            Dictionary<ulong, Puck> puckMap = PuckMapField.GetValue(player) as Dictionary<ulong, Puck>;
            Puck puck;
            return puckMap != null && puckMap.TryGetValue(recordedNetworkObjectId, out puck) ? puck : null;
        }

        private void AppendEvent(int tick, string eventName, object eventData)
        {
            if (eventName == "PlayerBodyMove" && eventData is ReplayBodyPoseFrame)
            {
                this.AppendBodyMove(tick, (ReplayBodyPoseFrame)eventData);
                return;
            }

            if (eventName == "StickMove" && eventData is ReplayStickPoseFrame)
            {
                this.AppendStickMove(tick, (ReplayStickPoseFrame)eventData);
                return;
            }

            if (eventName == "PuckMove" && eventData is ReplayPuckPoseFrame)
            {
                this.AppendPuckMove(tick, (ReplayPuckPoseFrame)eventData);
                return;
            }

            if (eventName == "PlayerInput" && eventData is ReplayInputFrame)
            {
                this.AppendPlayerInput(tick, (ReplayInputFrame)eventData);
                return;
            }

            if (eventName == "PlayerBodySpawned" && eventData is ReplayPlayerBodySpawned)
            {
                ReplayPlayerBodySpawned spawned = (ReplayPlayerBodySpawned)eventData;
                this.EndBodyTrack(spawned.OwnerClientId, tick);
                BodyTracks tracks = new BodyTracks(spawned.OwnerClientId, tick);
                spawned.PoseTrack = tracks.Pose;
                spawned.StateTrack = tracks.State;
                spawned.InputTrack = tracks.Input;
                this.bodyTracks[spawned.OwnerClientId] = tracks;
                this.allBodyTracks.Add(tracks);
                this.recording.AddEvent(tick, VanillaReplayEvent(eventName), spawned);
                return;
            }

            if (eventName == "StickSpawned" && eventData is ReplayStickSpawned)
            {
                ReplayStickSpawned spawned = (ReplayStickSpawned)eventData;
                ReplayTrack<ReplayPoseSample> track = new ReplayTrack<ReplayPoseSample>(0);
                spawned.PoseTrack = track;
                this.stickTracks[spawned.OwnerClientId] = track;
                this.recording.AddEvent(tick, VanillaReplayEvent(eventName), spawned);
                return;
            }

            if (eventName == "PuckSpawned" && eventData is ReplayPuckSpawned)
            {
                ReplayPuckSpawned spawned = (ReplayPuckSpawned)eventData;
                ReplayTrack<ReplayPoseSample> track = new ReplayTrack<ReplayPoseSample>(0);
                spawned.PoseTrack = track;
                this.puckTracks[spawned.NetworkObjectId] = track;
                this.recording.AddEvent(tick, VanillaReplayEvent(eventName), spawned);
                return;
            }

            if (IsSupportedDiscreteEvent(eventName))
            {
                this.recording.AddEvent(tick, VanillaReplayEvent(eventName), eventData);
                this.RemoveDespawnedTracks(tick, eventName, eventData);
            }
        }

        private void AppendBodyMove(int tick, ReplayBodyPoseFrame move)
        {
            BodyTracks tracks;
            if (!this.bodyTracks.TryGetValue(move.OwnerClientId, out tracks))
            {
                return;
            }

            tracks.Pose.Append(tick, CreatePose(move.Position, move.Rotation, move.LinearVelocity, move.AngularVelocity));
            if (move.HasBodyState)
            {
                tracks.State.Append(tick, new ReplayPlayerBodyStateSample
                {
                    Stamina = move.Stamina,
                    Speed = move.Speed,
                    IsSprinting = move.IsSprinting,
                    IsSliding = move.IsSliding,
                    IsStopping = move.IsStopping,
                    IsExtendedLeft = move.IsExtendedLeft,
                    IsExtendedRight = move.IsExtendedRight
                });
            }
            tracks.ExtendedState.Append(tick, new ExtendedBodyState
            {
                HasFallen = move.HasFallen,
                HasBodyState = move.HasBodyState,
                IsSliding = move.IsSliding,
                IsExtendedLeft = move.IsExtendedLeft,
                IsExtendedRight = move.IsExtendedRight,
                HasLegPads = move.HasLegPads,
                LeftPadState = move.LeftPadState,
                RightPadState = move.RightPadState,
                LeftPadLocalPosition = move.LeftPadLocalPosition,
                LeftPadLocalRotation = move.LeftPadLocalRotation,
                RightPadLocalPosition = move.RightPadLocalPosition,
                RightPadLocalRotation = move.RightPadLocalRotation,
                IsHybridLeft = move.IsHybridLeft,
                IsHybridRight = move.IsHybridRight
            });
        }

        private void AppendStickMove(int tick, ReplayStickPoseFrame move)
        {
            ReplayTrack<ReplayPoseSample> track;
            if (this.stickTracks.TryGetValue(move.OwnerClientId, out track))
            {
                track.Append(tick, CreatePose(move.Position, move.Rotation, move.LinearVelocity, move.AngularVelocity));
            }
        }

        private void AppendPuckMove(int tick, ReplayPuckPoseFrame move)
        {
            ReplayTrack<ReplayPoseSample> track;
            if (this.puckTracks.TryGetValue(move.NetworkObjectId, out track))
            {
                track.Append(tick, CreatePose(move.Position, move.Rotation, move.LinearVelocity, move.AngularVelocity));
            }
        }

        private void AppendPlayerInput(int tick, ReplayInputFrame input)
        {
            BodyTracks tracks;
            if (this.bodyTracks.TryGetValue(input.OwnerClientId, out tracks))
            {
                tracks.Input.Append(tick, new ReplayPlayerInputSample
                {
                    LookAngleInput = input.LookAngleInput,
                    BladeAngleInput = input.BladeAngleInput,
                    TrackInput = input.TrackInput,
                    LookInput = input.LookInput
                });
                tracks.MoveInput.Append(tick, input.MoveInput);
            }
        }

        private void ApplyExtendedBodyAndInputState(int tick)
        {
            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            if (playerManager == null)
            {
                return;
            }

            for (int i = 0; i < this.allBodyTracks.Count; i++)
            {
                BodyTracks tracks = this.allBodyTracks[i];
                if (tick < tracks.StartTick || tick > tracks.EndTick)
                {
                    continue;
                }

                Player player = PlayerRegistry.GetReplayPlayerByClientId(tracks.OwnerClientId);
                if (player == null || player.PlayerBody == null)
                {
                    continue;
                }

                ExtendedBodyState state;
                if (tracks.ExtendedState.TryGetAtOrBefore(tick, out state))
                {
                    ReplayGoaliePadCapture.ApplyFromExtended(
                        player,
                        state.HasFallen,
                        state.HasLegPads,
                        state.LeftPadState,
                        state.RightPadState,
                        state.LeftPadLocalPosition,
                        state.LeftPadLocalRotation,
                        state.RightPadLocalPosition,
                        state.RightPadLocalRotation,
                        state.HasBodyState,
                        state.IsSliding,
                        state.IsExtendedLeft,
                        state.IsExtendedRight);
                }

                ReplayPlayerInputSample input;
                if (player.PlayerInput != null && tracks.Input.TryGetAtOrBefore(tick, out input))
                {
                    player.PlayerInput.LookAngleInput.ClientValue = input.LookAngleInput;
                    player.PlayerInput.LookAngleInput.ServerValue = input.LookAngleInput;
                    player.PlayerInput.BladeAngleInput.ClientValue = input.BladeAngleInput;
                    player.PlayerInput.BladeAngleInput.ServerValue = input.BladeAngleInput;
                    player.PlayerInput.TrackInput.ClientValue = input.TrackInput;
                    player.PlayerInput.TrackInput.ServerValue = input.TrackInput;
                    player.PlayerInput.LookInput.ClientValue = input.LookInput;
                    player.PlayerInput.LookInput.ServerValue = input.LookInput;
                }

                Vector2 moveInput;
                if (player.PlayerInput != null && tracks.MoveInput.TryGetAtOrBefore(tick, out moveInput))
                {
                    player.PlayerInput.MoveInput.ClientValue = moveInput;
                    player.PlayerInput.MoveInput.ServerValue = moveInput;
                }
            }
        }

        private void ApplyInterpolatedPadPoses(int fromTick, int toTick, float interpolation)
        {
            PlayerManager playerManager = PuckRefs.Find<PlayerManager>();
            if (playerManager == null)
            {
                return;
            }

            for (int i = 0; i < this.allBodyTracks.Count; i++)
            {
                BodyTracks tracks = this.allBodyTracks[i];
                if (fromTick < tracks.StartTick || fromTick > tracks.EndTick)
                {
                    continue;
                }

                ExtendedBodyState fromState;
                if (!tracks.ExtendedState.TryGetAtOrBefore(fromTick, out fromState))
                {
                    continue;
                }

                Player player = PlayerRegistry.GetReplayPlayerByClientId(tracks.OwnerClientId);
                if (player == null)
                {
                    continue;
                }

                if (!fromState.HasLegPads)
                {
                    // Pre-v8: no pad channels — synthesize from recorded slide/extend flags.
                    ReplayGoaliePadCapture.ApplyFromExtended(
                        player,
                        fromState.HasFallen,
                        false,
                        0,
                        0,
                        Vector3.zero,
                        Quaternion.identity,
                        Vector3.zero,
                        Quaternion.identity,
                        fromState.HasBodyState,
                        fromState.IsSliding,
                        fromState.IsExtendedLeft,
                        fromState.IsExtendedRight);
                    continue;
                }

                ExtendedBodyState toState;
                if (!tracks.ExtendedState.TryGetAtOrBefore(toTick, out toState) || !toState.HasLegPads)
                {
                    toState = fromState;
                }

                ReplayGoaliePadCapture.ApplyFromExtended(
                    player,
                    interpolation < 0.5f ? fromState.HasFallen : toState.HasFallen,
                    true,
                    interpolation < 0.5f ? fromState.LeftPadState : toState.LeftPadState,
                    interpolation < 0.5f ? fromState.RightPadState : toState.RightPadState,
                    Vector3.Lerp(fromState.LeftPadLocalPosition, toState.LeftPadLocalPosition, interpolation),
                    Quaternion.Slerp(fromState.LeftPadLocalRotation, toState.LeftPadLocalRotation, interpolation),
                    Vector3.Lerp(fromState.RightPadLocalPosition, toState.RightPadLocalPosition, interpolation),
                    Quaternion.Slerp(fromState.RightPadLocalRotation, toState.RightPadLocalRotation, interpolation),
                    false,
                    false,
                    false,
                    false);
            }
        }

        private void RemoveDespawnedTracks(int tick, string eventName, object eventData)
        {
            if (eventName == "PlayerDespawned" && eventData is ReplayPlayerDespawned)
            {
                ulong ownerClientId = ((ReplayPlayerDespawned)eventData).OwnerClientId;
                this.EndBodyTrack(ownerClientId, tick);
                this.stickTracks.Remove(ownerClientId);
            }
            else if (eventName == "PlayerBodyDespawned" && eventData is ReplayPlayerBodyDespawned)
            {
                this.EndBodyTrack(((ReplayPlayerBodyDespawned)eventData).OwnerClientId, tick);
            }
            else if (eventName == "StickDespawned" && eventData is ReplayStickDespawned)
            {
                this.stickTracks.Remove(((ReplayStickDespawned)eventData).OwnerClientId);
            }
            else if (eventName == "PuckDespawned" && eventData is ReplayPuckDespawned)
            {
                this.puckTracks.Remove(((ReplayPuckDespawned)eventData).NetworkObjectId);
            }
        }

        private void EndBodyTrack(ulong ownerClientId, int tick)
        {
            BodyTracks tracks;
            if (!this.bodyTracks.TryGetValue(ownerClientId, out tracks))
            {
                return;
            }

            tracks.EndTick = Math.Max(tracks.StartTick, tick - 1);
            this.bodyTracks.Remove(ownerClientId);
        }

        private static ReplayEventType VanillaReplayEvent(string eventName)
        {
            ReplayEventType type;
            if (Enum.TryParse(eventName, out type))
            {
                return type;
            }

            return ReplayEventType.PlayerSpawned;
        }

        private static bool IsSupportedDiscreteEvent(string eventName)
        {
            return eventName == "PlayerSpawned" ||
                eventName == "PlayerDespawned" ||
                eventName == "PlayerBodyDespawned" ||
                eventName == "StickDespawned" ||
                eventName == "PuckDespawned" ||
                eventName == "SlowMotion" ||
                eventName == "CellyCam";
        }

        private static ReplayPoseSample CreatePose(Vector3 position, Quaternion rotation, Vector3 linearVelocity, Vector3 angularVelocity)
        {
            return new ReplayPoseSample
            {
                Position = position,
                Rotation = rotation,
                LinearVelocity = linearVelocity,
                AngularVelocity = angularVelocity
            };
        }

        private static SynchronizedObjectPose InterpolatePose(ReplayPoseSample from, ReplayPoseSample to, float fraction)
        {
            return new SynchronizedObjectPose
            {
                Position = Vector3.Lerp(from.Position, to.Position, fraction),
                Rotation = Quaternion.Slerp(from.Rotation, to.Rotation, fraction),
                LinearVelocity = Vector3.Lerp(from.LinearVelocity, to.LinearVelocity, fraction),
                AngularVelocity = Vector3.Lerp(from.AngularVelocity, to.AngularVelocity, fraction)
            };
        }

        private static void AddMissing(List<string> missing, MemberInfo member, string name)
        {
            if (member == null)
            {
                missing.Add(name);
            }
        }

        private sealed class BodyTracks
        {
            public BodyTracks(ulong ownerClientId, int startTick)
            {
                this.OwnerClientId = ownerClientId;
                this.StartTick = startTick;
                this.EndTick = int.MaxValue;
            }

            public readonly ulong OwnerClientId;
            public readonly int StartTick;
            public int EndTick;
            public readonly ReplayTrack<ReplayPoseSample> Pose = new ReplayTrack<ReplayPoseSample>(0);
            public readonly ReplayTrack<ReplayPlayerBodyStateSample> State = new ReplayTrack<ReplayPlayerBodyStateSample>(0);
            public readonly ReplayTrack<ReplayPlayerInputSample> Input = new ReplayTrack<ReplayPlayerInputSample>(0);
            public readonly ReplayTrack<Vector2> MoveInput = new ReplayTrack<Vector2>(0);
            public readonly ReplayTrack<ExtendedBodyState> ExtendedState = new ReplayTrack<ExtendedBodyState>(0);
        }

        private struct ExtendedBodyState
        {
            public bool HasFallen;
            public bool HasBodyState;
            public bool IsSliding;
            public bool IsExtendedLeft;
            public bool IsExtendedRight;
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
    }
}
