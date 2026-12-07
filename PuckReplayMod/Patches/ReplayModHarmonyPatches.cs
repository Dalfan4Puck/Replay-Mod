using System;
using HarmonyLib;
using DG.Tweening;
using System.Collections.Generic;
using System.Reflection;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace PuckReplayMod
{
    [HarmonyPatch(typeof(UIManager), "Awake")]
    public static class UIManagerAwakePatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIManager __instance)
        {
            ReplayModController instance = ReplayModController.Instance;
            if (instance != null)
            {
                instance.OnUiManagerAwake(__instance);
            }
        }
    }

    [HarmonyPatch(typeof(UIMainMenu), "Initialize")]
    public static class UIMainMenuInitializePatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIMainMenu __instance)
        {
            ReplayModController instance = ReplayModController.Instance;
            if (instance != null)
            {
                instance.OnMainMenuInitialized(__instance, __instance != null ? __instance.View : null);
            }
        }
    }

    [HarmonyPatch(typeof(UIPauseMenu), "Initialize")]
    public static class UIPauseMenuInitializePatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIPauseMenu __instance)
        {
            ReplayModController instance = ReplayModController.Instance;
            if (instance != null)
            {
                instance.OnPauseMenuInitialized(__instance, __instance != null ? __instance.View : null);
            }
        }
    }

    [HarmonyPatch(typeof(UINavigator), "OnPauseActionPerformed")]
    public static class UIManagerPauseActionReplayManagerClosePatch
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            ReplayModController instance = ReplayModController.Instance;
            if (instance == null || instance.Ui == null)
            {
                return true;
            }

            return !instance.Ui.TryCloseManager();
        }
    }

    [HarmonyPatch(typeof(UIScoreboard), "Render")]
    public static class ScoreboardReplayPlayersPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(UIScoreboard __instance)
        {
            if (!ReplayInputBlocker.IsPlaybackActive() || __instance == null)
            {
                return true;
            }

            FieldInfo rowsField = AccessTools.Field(typeof(UIScoreboard), "playerRows");
            object rows = rowsField != null ? rowsField.GetValue(__instance) : null;
            MethodInfo reconcile = rows != null ? AccessTools.Method(rows.GetType(), "Reconcile") : null;
            if (reconcile == null)
            {
                return true;
            }

            List<Player> players = new List<Player>();
            foreach (Player player in PlayerRegistry.GetReplayPlayers())
            {
                if (player != null)
                {
                    players.Add(player);
                }
            }

            reconcile.Invoke(rows, new object[] { players });
            MethodInfo sort = AccessTools.Method(rows.GetType(), "Sort");
            FieldInfo compare = AccessTools.Field(typeof(UIScoreboard), "comparePlayers");
            if (sort != null && compare != null)
            {
                sort.Invoke(rows, new object[] { compare.GetValue(__instance) });
            }

            MethodInfo styleServer = AccessTools.Method(typeof(UIScoreboard), "StyleServer");
            if (styleServer != null)
            {
                styleServer.Invoke(__instance, new object[] { GlobalStateManager.Server, players.Count });
            }

            return false;
        }
    }

    [HarmonyPatch(typeof(UITeamSelect), "get_ShouldBeVisible")]
    public static class TeamSelectHiddenDuringReplayPatch
    {
        [HarmonyPostfix]
        public static void Postfix(ref bool __result)
        {
            if (ReplayInputBlocker.IsPlaybackActive())
            {
                __result = false;
            }
        }
    }

    [HarmonyPatch(typeof(UIPositionSelect), "get_ShouldBeVisible")]
    public static class PositionSelectHiddenDuringReplayPatch
    {
        [HarmonyPostfix]
        public static void Postfix(ref bool __result)
        {
            if (ReplayInputBlocker.IsPlaybackActive())
            {
                __result = false;
            }
        }
    }

    [HarmonyPatch(typeof(UIChat), "StartInput")]
    public static class ChatInputStartDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            return !ReplayInputBlocker.ShouldBlockLiveChatDuringPlayback();
        }
    }

    [HarmonyPatch(typeof(UINavigator), "OnAllChatActionPerformed")]
    public static class AllChatActionDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            return !ReplayInputBlocker.ShouldBlockLiveChatDuringPlayback();
        }
    }

    [HarmonyPatch(typeof(UINavigator), "OnTeamChatActionPerformed")]
    public static class TeamChatActionDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            return !ReplayInputBlocker.ShouldBlockLiveChatDuringPlayback();
        }
    }

    [HarmonyPatch(typeof(UIChat), "OnChatMessageAdded")]
    public static class ChatNotificationSoundDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            return !ReplayInputBlocker.IsPlaybackActive();
        }
    }

    [HarmonyPatch(typeof(ChatManager), "Client_SendChatMessage")]
    public static class ChatSendDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            return !ReplayInputBlocker.ShouldBlockLiveChatDuringPlayback();
        }
    }

    [HarmonyPatch(typeof(ChatManager), "Client_QuickChatAction")]
    public static class QuickChatActionDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(ChatManager __instance)
        {
            return !ReplayInputBlocker.ShouldBlockLiveChatDuringPlayback();
        }
    }

    public static class ReplayServerChatCommandGameModeFallbackPatch
    {
        public static IEnumerable<MethodBase> TargetMethods()
        {
            MethodInfo method = AccessTools.Method(typeof(StandardGameMode<PublicGameModeConfig>), "OnChatCommand");
            if (method != null)
            {
                yield return method;
            }

            method = AccessTools.Method(typeof(StandardGameMode<CompetitiveGameModeConfig>), "OnChatCommand");
            if (method != null)
            {
                yield return method;
            }

            method = AccessTools.Method(typeof(BaseGameMode<PublicGameModeConfig>), "OnChatCommand");
            if (method != null)
            {
                yield return method;
            }

            method = AccessTools.Method(typeof(BaseGameMode<CompetitiveGameModeConfig>), "OnChatCommand");
            if (method != null)
            {
                yield return method;
            }
        }

        [HarmonyPrefix]
        public static bool Prefix(object __instance, Player player, string command, string[] args)
        {
            if (!ServerReplayCommandService.IsReplayCommand(command))
            {
                return true;
            }

            return !ServerReplayCommandService.TryHandlePatchedCommand(player, command, args, ResolveChatManager(__instance));
        }

        private static ChatManager ResolveChatManager(object gameMode)
        {
            Type type = gameMode != null ? gameMode.GetType() : null;
            while (type != null)
            {
                FieldInfo field = AccessTools.Field(type, "ChatManager");
                if (field != null)
                {
                    ChatManager manager = field.GetValue(gameMode) as ChatManager;
                    if (manager != null)
                    {
                        return manager;
                    }
                }

                type = type.BaseType;
            }

            return PuckRefs.Find<ChatManager>();
        }
    }

    [HarmonyPatch(typeof(Player), "Client_RequestTeamRpc")]
    public static class PlayerRequestTeamDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Player __instance, PlayerTeam team, RpcParams rpcParams)
        {
            return !ReplayInputBlocker.ShouldBlock(__instance);
        }
    }

    [HarmonyPatch(typeof(Player), "Client_RequestTeamSelectRpc")]
    public static class PlayerRequestTeamSelectDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Player __instance, RpcParams rpcParams)
        {
            return !ReplayInputBlocker.ShouldBlock(__instance);
        }
    }

    [HarmonyPatch(typeof(Player), "Client_RequestPositionSelectRpc")]
    public static class PlayerRequestPositionSelectDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Player __instance, RpcParams rpcParams)
        {
            return !ReplayInputBlocker.ShouldBlock(__instance);
        }
    }

    [HarmonyPatch(typeof(Player), "Client_RequestClaimPositionRpc")]
    public static class PlayerRequestClaimPositionDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Player __instance, NetworkObjectReference playerPositionReference, RpcParams rpcParams)
        {
            return !ReplayInputBlocker.ShouldBlock(__instance);
        }
    }

    [HarmonyPatch(typeof(Player), "Client_RequestHandednessRpc")]
    public static class PlayerRequestHandednessDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Player __instance, PlayerHandedness handedness, RpcParams rpcParams)
        {
            return !ReplayInputBlocker.ShouldBlock(__instance);
        }
    }

    [HarmonyPatch(typeof(PuckManager), "OnPucksForPhaseSpawnRequested")]
    public static class PuckManagerSpawnPucksForPhaseDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(PucksForPhaseSpawnRequested message)
        {
            if (!ReplayInputBlocker.IsPlaybackActive())
            {
                return true;
            }

            ReplayModLog.Info("Blocked normal phase puck spawning during replay playback: " + message.Phase);
            return false;
        }
    }

    [HarmonyPatch(typeof(PuckManager), "OnPuckSpawnRequested")]
    public static class PuckManagerSpawnPuckDuringReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(PuckSpawnRequested message)
        {
            if (!ReplayInputBlocker.IsPlaybackActive() || message.IsReplay)
            {
                if (ReplayInputBlocker.IsPlaybackActive() && message.IsReplay)
                {
                    ReplayModLog.Info("Allowing replay puck spawn during replay playback.");
                }

                return true;
            }

            ReplayModLog.Info("Blocked normal puck spawn during replay playback.");
            return false;
        }
    }

    [HarmonyPatch(typeof(Goal), "Server_ReportPuckEntered")]
    public static class GoalPuckEnterDuringReplayPlaybackPatch
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            if (!ReplayInputBlocker.IsPlaybackActive())
            {
                return true;
            }

            // Replay owns score phases/announcements. Live net detection would show
            // "BLUE/RED SCORES!" without a matching leave-phase hide.
            return false;
        }
    }

    [HarmonyPatch(typeof(UIAnnouncements), "ShowScore")]
    public static class UIAnnouncementsShowScoreDuringReplayPlaybackPatch
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            // Allow only the explicit sync from ReplayGameStatePlaybackService.
            return !ReplayInputBlocker.IsPlaybackActive() ||
                ReplayGameStatePlaybackService.IsApplyingReplayGameState;
        }
    }

    [HarmonyPatch(typeof(ReplayManager), "Server_StartReplaying")]
    public static class ReplayManagerStartGameReplayDuringPlaybackPatch
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            if (!ReplayInputBlocker.ShouldBlockNativeGameReplayDuringPlayback())
            {
                return true;
            }

            ReplayModLog.Info("Blocked native goal replay start during Replay Mod playback.");
            return false;
        }
    }

    [HarmonyPatch(typeof(ReplayManager), "Server_StopReplaying")]
    public static class ReplayManagerStopGameReplayDuringPlaybackPatch
    {
        [HarmonyPrefix]
        public static bool Prefix()
        {
            if (!ReplayInputBlocker.ShouldBlockNativeGameReplayDuringPlayback())
            {
                return true;
            }

            ReplayModLog.Info("Blocked native goal replay stop during Replay Mod playback.");
            return false;
        }
    }

    [HarmonyPatch]
    public static class EventManagerGameStateDuringReplayPlaybackPatch
    {
        public static MethodBase TargetMethod()
        {
            foreach (MethodInfo method in typeof(EventManager).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (method.Name != "Trigger" || !method.IsGenericMethodDefinition || method.GetParameters().Length != 1)
                {
                    continue;
                }

                return method.MakeGenericMethod(typeof(GameStateChanged));
            }

            return null;
        }

        [HarmonyPrefix]
        public static bool Prefix(GameStateChanged message)
        {
            if (!ReplayGameStatePlaybackService.IsApplyingReplayGameState)
            {
                return true;
            }

            Action<GameStateChanged>[] listeners = GameStateListeners();
            if (listeners == null)
            {
                return false;
            }

            for (int i = 0; i < listeners.Length; i++)
            {
                Action<GameStateChanged> listener = listeners[i];
                if (IsGameModeStateListener(listener))
                {
                    continue;
                }

                try
                {
                    listener(message);
                }
                catch (Exception exception)
                {
                    ReplayModLog.Warning("Replay game-state UI listener failed: " + exception.Message);
                }
            }

            return false;
        }

        private static Action<GameStateChanged>[] GameStateListeners()
        {
            Type channel = typeof(EventManager).GetNestedType("Channel`1", BindingFlags.NonPublic);
            if (channel == null)
            {
                return null;
            }

            FieldInfo field = channel.MakeGenericType(typeof(GameStateChanged)).GetField(
                "Listeners",
                BindingFlags.Static | BindingFlags.NonPublic);
            return field != null ? field.GetValue(null) as Action<GameStateChanged>[] : null;
        }

        private static bool IsGameModeStateListener(Delegate listener)
        {
            if (listener == null)
            {
                return false;
            }

            object target = listener.Target;
            Type type = target != null ? target.GetType() : listener.Method.DeclaringType;
            while (type != null)
            {
                if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(BaseGameMode<>))
                {
                    return true;
                }

                type = type.BaseType;
            }

            return false;
        }
    }

    [HarmonyPatch(typeof(Stick), "FixedUpdate")]
    public static class StickFixedUpdateDuringReplayPatch
    {
        private static readonly FieldInfo BladeAngleStepField = AccessTools.Field(typeof(Stick), "bladeAngleStep");
        private static readonly FieldInfo RotationContainerField = AccessTools.Field(typeof(Stick), "rotationContainer");

        [HarmonyPrefix]
        public static bool Prefix(Stick __instance)
        {
            if (!ReplayInputBlocker.IsReplayStick(__instance))
            {
                return true;
            }

            ApplyReplayStickBladeTilt(__instance);
            return false;
        }

        private static void ApplyReplayStickBladeTilt(Stick stick)
        {
            if (stick == null || BladeAngleStepField == null || RotationContainerField == null)
            {
                return;
            }

            Player player = stick.Player;
            PlayerInput input = player != null ? player.PlayerInput : null;
            GameObject rotationContainer = RotationContainerField.GetValue(stick) as GameObject;
            if (input == null || rotationContainer == null)
            {
                return;
            }

            object bladeAngleStepValue = BladeAngleStepField.GetValue(stick);
            float bladeAngleStep = bladeAngleStepValue is float ? (float)bladeAngleStepValue : 12.5f;
            float angle = (float)input.BladeAngleInput.ServerValue * bladeAngleStep;
            rotationContainer.transform.localRotation = Quaternion.AngleAxis(angle, Vector3.forward);
        }
    }

    [HarmonyPatch(typeof(Movement), nameof(Movement.Speed), MethodType.Getter)]
    public static class ReplayMovementSpeedPatch
    {
        private static float nextDiagnosticRealtime;

        [HarmonyPrefix]
        public static bool Prefix(Movement __instance, ref float __result)
        {
            PlayerBody body = __instance != null ? __instance.GetComponent<PlayerBody>() : null;
            if (body == null || !ReplayInputBlocker.IsReplayPlayerBodyDuringPlayback(body))
            {
                return true;
            }

            // Paused FixedUpdate never re-runs Server_UpdateAudio; report 0 speed so any
            // leftover consumers (and diagnostics) match a frozen frame.
            if (ReplayPlaybackRuntime.IsPaused)
            {
                __result = 0f;
                return false;
            }

            SynchronizedObject synchronizedObject = __instance.SynchronizedObject;
            if (synchronizedObject == null)
            {
                return true;
            }

            Vector3 velocity = synchronizedObject.GetPose().LinearVelocity;
            __result = new Vector3(velocity.x, 0f, velocity.z).magnitude;
            LogAudioVelocityDiagnostic(__instance, __result);
            return false;
        }

        private static void LogAudioVelocityDiagnostic(Movement movement, float poseSpeed)
        {
            ReplayModController controller = ReplayModController.Instance;
            if (controller == null || controller.Settings == null || !controller.Settings.EnableDebugProfiling)
            {
                return;
            }

            float realtime = Time.realtimeSinceStartup;
            if (realtime < nextDiagnosticRealtime)
            {
                return;
            }

            nextDiagnosticRealtime = realtime + 1f;
            Vector3 rigidbodyVelocity = movement.Rigidbody != null ? movement.Rigidbody.linearVelocity : Vector3.zero;
            float rigidbodySpeed = new Vector3(rigidbodyVelocity.x, 0f, rigidbodyVelocity.z).magnitude;
            PlayerBody body = movement != null ? movement.GetComponent<PlayerBody>() : null;
            ulong ownerClientId = body != null && body.Player != null ? body.Player.OwnerClientId : 0UL;
            ReplayModLog.Info(
                "[Replay Audio] owner=" + ownerClientId +
                ", poseSpeed=" + poseSpeed.ToString("0.000") +
                ", rigidbodySpeed=" + rigidbodySpeed.ToString("0.000") +
                ", grounded=" + (body != null && body.IsGrounded) +
                ", tractionLost=" + (body != null && body.Skate != null && body.Skate.IsTractionLost) + ".");
        }
    }

    /// <summary>
    /// Native SynchronizedObject pose drive assigns rigidbody velocities every tick.
    /// Replay actors are kinematic, so Unity logs millions of
    /// "Setting linear/angular velocity of a kinematic body is not supported" lines
    /// and scrubbing becomes unusable. Skip those setters during playback.
    /// </summary>
    [HarmonyPatch(typeof(Rigidbody), nameof(Rigidbody.linearVelocity), MethodType.Setter)]
    public static class ReplayKinematicLinearVelocityPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Rigidbody __instance)
        {
            return __instance == null ||
                !__instance.isKinematic ||
                !ReplayInputBlocker.IsPlaybackActive();
        }
    }

    [HarmonyPatch(typeof(Rigidbody), nameof(Rigidbody.angularVelocity), MethodType.Setter)]
    public static class ReplayKinematicAngularVelocityPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Rigidbody __instance)
        {
            return __instance == null ||
                !__instance.isKinematic ||
                !ReplayInputBlocker.IsPlaybackActive();
        }
    }

    [HarmonyPatch(typeof(Skate), "FixedUpdate")]
    public static class ReplaySkateFixedUpdatePatch
    {
        private static readonly FieldInfo TractionField = AccessTools.Field(typeof(Skate), "traction");

        [HarmonyPrefix]
        public static bool Prefix(Skate __instance)
        {
            if (__instance == null ||
                __instance.SynchronizedObject == null ||
                __instance.MovementDirection == null ||
                !ReplayInputBlocker.IsPlaybackActive())
            {
                return true;
            }

            PlayerBody playerBody = __instance.GetComponent<PlayerBody>();
            if (!ReplayInputBlocker.IsReplayPlayerBodyDuringPlayback(playerBody))
            {
                return true;
            }

            float traction = 0.15f;
            if (TractionField != null)
            {
                object value = TractionField.GetValue(__instance);
                if (value is float)
                {
                    traction = (float)value;
                }
            }

            Vector3 localVelocity = __instance.MovementDirection.InverseTransformVector(__instance.SynchronizedObject.GetPose().LinearVelocity);
            float lateralVelocity = -localVelocity.x;
            __instance.IsTractionLost = lateralVelocity > traction * Time.fixedDeltaTime;
            return false;
        }
    }

    [HarmonyPatch(typeof(PlayerBody), "FixedUpdate")]
    public static class PlayerBodyFixedUpdateDuringPausedReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(PlayerBody __instance)
        {
            return !ReplayInputBlocker.IsPausedReplayPlayerBodyDuringPlayback(__instance);
        }
    }

    [HarmonyPatch(typeof(PlayerLegPad), "Update")]
    public static class PlayerLegPadUpdateDuringReplayPatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(int.MinValue)]
        public static void Postfix(PlayerLegPad __instance)
        {
            ReplayGoaliePadCapture.TryOverrideUpdate(__instance);
        }
    }

    [HarmonyPatch(typeof(Puck), "FixedUpdate")]
    public static class PuckFixedUpdateDuringPausedReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Puck __instance)
        {
            return !ReplayInputBlocker.IsPausedReplayPuckDuringPlayback(__instance);
        }
    }

    [HarmonyPatch(typeof(Puck), "OnCollisionExit")]
    public static class PuckCollisionExitDuringPausedReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(Puck __instance)
        {
            return !ReplayInputBlocker.IsPausedReplayPuckDuringPlayback(__instance);
        }
    }

    [HarmonyPatch(typeof(Puck), "OnCollisionEnter")]
    public static class PuckCollisionEnterRecordPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Puck __instance, Collision collision)
        {
            ReplayContactCapture.NotifyCollision(__instance, collision, true);
        }
    }

    [HarmonyPatch(typeof(Puck), "OnCollisionExit")]
    public static class PuckCollisionExitRecordPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Puck __instance, Collision collision)
        {
            ReplayContactCapture.NotifyCollision(__instance, collision, false);
        }
    }

    [HarmonyPatch(typeof(StickPositioner), "FixedUpdate")]
    public static class StickPositionerFixedUpdateDuringPausedReplayPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(StickPositioner __instance)
        {
            return !ReplayInputBlocker.IsPausedReplayStickPositionerDuringPlayback(__instance);
        }
    }

    [HarmonyPatch(typeof(Player), "Server_SpawnSpectatorCamera")]
    public static class PlayerSpawnSpectatorCameraDuringReplayPatch
    {
        [HarmonyPrefix]
        public static void Prefix(Player __instance, ref Vector3 position, ref Quaternion rotation)
        {
            if (!ReplayInputBlocker.ShouldUseReplaySpectatorCamera(__instance))
            {
                return;
            }

            position = NativeReplayPlaybackService.ReplaySpectatorSpawnPosition;
            rotation = NativeReplayPlaybackService.ReplaySpectatorSpawnRotation;
        }
    }

    [HarmonyPatch(typeof(ReplayPlayback), "Server_OnBeforeSimulate")]
    public static class ReplayPlayerControlledPlaybackUpdatePatch
    {
        [HarmonyPrefix]
        public static bool Prefix(ReplayPlayback __instance, float deltaTime)
        {
            return !ReplayPlaybackRuntime.TryUpdateControlledReplay(__instance, deltaTime);
        }
    }

    [HarmonyPatch(typeof(PlayerInput), "Update")]
    public static class ReplayPlayerInputUpdateDuringPlaybackPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(PlayerInput __instance)
        {
            return !ReplayInputBlocker.IsReplayPlayerInputDuringPlayback(__instance);
        }
    }

    [HarmonyPatch(typeof(PlayerInput), "UpdateLookAngle")]
    public static class ReplayPlayerLookInputDuringPlaybackPatch
    {
        [HarmonyPrefix]
        public static bool Prefix(PlayerInput __instance)
        {
            return !ReplayInputBlocker.IsReplayPlayerInputDuringPlayback(__instance);
        }
    }

    [HarmonyPatch(typeof(SpectatorCamera), "Update")]
    public static class SpectatorCameraReplayUiInputPatch
    {
        private static readonly FieldInfo MovementSpeedField = AccessTools.Field(typeof(SpectatorCamera), "movementSpeed");
        private static readonly FieldInfo PositionSmoothTimeField = AccessTools.Field(typeof(SpectatorCamera), "positionSmoothTime");
        private static readonly FieldInfo LookSmoothingField = AccessTools.Field(typeof(SpectatorCamera), "lookSmoothing");
        private static readonly FieldInfo PitchMinField = AccessTools.Field(typeof(SpectatorCamera), "pitchMin");
        private static readonly FieldInfo PitchMaxField = AccessTools.Field(typeof(SpectatorCamera), "pitchMax");
        private static readonly FieldInfo PositionField = AccessTools.Field(typeof(SpectatorCamera), "position");
        private static readonly FieldInfo PositionVelocityField = AccessTools.Field(typeof(SpectatorCamera), "positionVelocity");
        private static readonly FieldInfo PitchField = AccessTools.Field(typeof(SpectatorCamera), "pitch");
        private static readonly FieldInfo YawField = AccessTools.Field(typeof(SpectatorCamera), "yaw");
        private static readonly FieldInfo TargetPitchField = AccessTools.Field(typeof(SpectatorCamera), "targetPitch");
        private static readonly FieldInfo TargetYawField = AccessTools.Field(typeof(SpectatorCamera), "targetYaw");

        [HarmonyPrefix]
        public static bool Prefix(SpectatorCamera __instance)
        {
            float deltaTime = Time.deltaTime;
            if (ReplayInputBlocker.TryApplyReplayPovCamera(__instance, deltaTime))
            {
                return false;
            }

            // Only remap free-cam vertical during replay; live spectating keeps Space/Ctrl.
            if (!ReplayInputBlocker.IsPlaybackActive() || __instance == null)
            {
                return true;
            }

            if (!__instance.IsOwner)
            {
                return false;
            }

            if (!HasRequiredFields())
            {
                return true;
            }

            float rightInput = (float)((InputManager.TurnRightAction.IsPressed() ? 1 : 0) + (InputManager.TurnLeftAction.IsPressed() ? -1 : 0));
            float verticalInput = GetReplayFreeCamVerticalInput();
            float forwardInput = (float)((InputManager.MoveForwardAction.IsPressed() ? 1 : 0) + (InputManager.MoveBackwardAction.IsPressed() ? -1 : 0));
            bool isSprinting = IsReplayFreeCamBoostHeld();
            Vector2 look = GetReplayLmbDragLook();

            float movementSpeed = GetFloat(__instance, MovementSpeedField);
            float positionSmoothTime = GetFloat(__instance, PositionSmoothTimeField);
            float lookSmoothing = GetFloat(__instance, LookSmoothingField);
            float pitchMin = GetFloat(__instance, PitchMinField);
            float pitchMax = GetFloat(__instance, PitchMaxField);
            Vector3 position = GetVector3(__instance, PositionField);
            Vector3 positionVelocity = GetVector3(__instance, PositionVelocityField);
            float pitch = GetFloat(__instance, PitchField);
            float yaw = GetFloat(__instance, YawField);
            float targetPitch = GetFloat(__instance, TargetPitchField);
            float targetYaw = GetFloat(__instance, TargetYawField);

            float speed = isSprinting ? movementSpeed * 2.5f : movementSpeed;
            position += __instance.transform.right * rightInput * speed * deltaTime;
            position += __instance.transform.up * verticalInput * speed * deltaTime;
            position += __instance.transform.forward * forwardInput * speed * deltaTime;
            __instance.transform.position = Vector3.SmoothDamp(__instance.transform.position, position, ref positionVelocity, positionSmoothTime, float.PositiveInfinity, deltaTime);

            targetPitch = Mathf.Clamp(targetPitch - look.y, pitchMin, pitchMax);
            targetYaw += look.x;
            pitch = Mathf.Lerp(pitch, targetPitch, lookSmoothing * deltaTime);
            yaw = Mathf.Lerp(yaw, targetYaw, lookSmoothing * deltaTime);
            __instance.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);

            PositionField.SetValue(__instance, position);
            PositionVelocityField.SetValue(__instance, positionVelocity);
            PitchField.SetValue(__instance, pitch);
            YawField.SetValue(__instance, yaw);
            TargetPitchField.SetValue(__instance, targetPitch);
            TargetYawField.SetValue(__instance, targetYaw);
            return false;
        }

        private static bool IsReplayFreeCamBoostHeld()
        {
            Keyboard keyboard = Keyboard.current;
            bool shiftHeld = keyboard != null &&
                ((keyboard.leftShiftKey != null && keyboard.leftShiftKey.isPressed) ||
                 (keyboard.rightShiftKey != null && keyboard.rightShiftKey.isPressed));
            return shiftHeld || InputManager.SprintAction.IsPressed();
        }

        /// <summary>Replay free-cam: E up, Q down (Space/Ctrl free for play-pause and seek modifiers).</summary>
        private static float GetReplayFreeCamVerticalInput()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return 0f;
            }

            bool up = keyboard.eKey != null && keyboard.eKey.isPressed;
            bool down = keyboard.qKey != null && keyboard.qKey.isPressed;
            if (up && !down)
            {
                return 1f;
            }

            if (down && !up)
            {
                return -1f;
            }

            return 0f;
        }

        private const float DefaultPlaybackLmbDragLookSensitivity = 0.6f;

        private static float GetReplayLmbDragLookSensitivity()
        {
            ReplayModController instance = ReplayModController.Instance;
            if (instance == null || instance.Settings == null)
            {
                return DefaultPlaybackLmbDragLookSensitivity;
            }

            return instance.Settings.PlaybackLmbDragLookSensitivity;
        }

        private static Vector2 GetReplayLmbDragLook()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null || mouse.rightButton == null || !mouse.rightButton.isPressed)
            {
                return Vector2.zero;
            }

            Vector2 delta = mouse.delta.ReadValue();
            float sensitivity = GetReplayLmbDragLookSensitivity();
            const float dragScale = 0.12f;
            return new Vector2(
                float.IsNaN(delta.x) ? 0f : delta.x * sensitivity * dragScale,
                float.IsNaN(delta.y) ? 0f : delta.y * sensitivity * dragScale);
        }

        private static bool HasRequiredFields()
        {
            return MovementSpeedField != null &&
                PositionSmoothTimeField != null &&
                LookSmoothingField != null &&
                PitchMinField != null &&
                PitchMaxField != null &&
                PositionField != null &&
                PositionVelocityField != null &&
                PitchField != null &&
                YawField != null &&
                TargetPitchField != null &&
                TargetYawField != null;
        }

        private static float GetFloat(SpectatorCamera camera, FieldInfo field)
        {
            object value = field.GetValue(camera);
            return value is float ? (float)value : 0f;
        }

        private static Vector3 GetVector3(SpectatorCamera camera, FieldInfo field)
        {
            object value = field.GetValue(camera);
            return value is Vector3 ? (Vector3)value : Vector3.zero;
        }
    }

    internal static class ReplayInputBlocker
    {
        public static bool ShouldBlock(Player player)
        {
            return IsPlaybackActive() &&
                player != null &&
                player.IsLocalPlayer;
        }

        public static bool ShouldUseReplaySpectatorCamera(Player player)
        {
            return IsPlaybackActive() &&
                player != null &&
                player.IsLocalPlayer;
        }

        public static bool ShouldHideObserverFromReplayScoreboard(Player player)
        {
            if (!IsPlaybackActive() || player == null || !player.IsLocalPlayer)
            {
                return false;
            }

            return !player.IsReplay;
        }

        public static bool IsPlaybackActive()
        {
            ReplayModController instance = ReplayModController.Instance;
            return instance != null &&
                instance.Playback != null &&
                instance.Playback.IsPlaybackActive;
        }

        public static bool ShouldBlockLiveChatDuringPlayback()
        {
            return IsPlaybackActive();
        }

        public static bool ShouldBlockNativeGameReplayDuringPlayback()
        {
            return IsPlaybackActive();
        }

        public static bool TryApplyReplayPovCamera(SpectatorCamera spectatorCamera, float deltaTime)
        {
            ReplayModController instance = ReplayModController.Instance;
            return instance != null &&
                instance.Playback != null &&
                instance.Playback.TryApplyPovCamera(spectatorCamera, deltaTime);
        }

        public static bool IsReplayStick(Stick stick)
        {
            if (!IsPlaybackActive() || stick == null)
            {
                return false;
            }

            Player player = stick.Player;
            return player != null &&
                player.IsReplay != null &&
                player.IsReplay;
        }

        public static bool IsReplayPlayerBodyDuringPlayback(PlayerBody playerBody)
        {
            if (!IsPlaybackActive() || playerBody == null)
            {
                return false;
            }

            Player player = playerBody.Player;
            return player != null &&
                player.IsReplay != null &&
                player.IsReplay;
        }

        public static bool IsReplayPlayerInputDuringPlayback(PlayerInput playerInput)
        {
            if (!IsPlaybackActive() || playerInput == null)
            {
                return false;
            }

            Player player = playerInput.Player;
            return player != null &&
                player.IsReplay != null &&
                player.IsReplay;
        }

        public static bool IsPausedReplayPlayerBodyDuringPlayback(PlayerBody playerBody)
        {
            return ReplayPlaybackRuntime.IsPaused && IsReplayPlayerBodyDuringPlayback(playerBody);
        }

        public static bool IsPausedReplayPuckDuringPlayback(Puck puck)
        {
            return IsPlaybackActive() &&
                ReplayPlaybackRuntime.IsPaused &&
                puck != null &&
                puck.IsReplay != null &&
                puck.IsReplay;
        }

        public static bool IsPausedReplayStickPositionerDuringPlayback(StickPositioner stickPositioner)
        {
            if (!IsPlaybackActive() || !ReplayPlaybackRuntime.IsPaused || stickPositioner == null)
            {
                return false;
            }

            Player player = stickPositioner.Player;
            return player != null &&
                player.IsReplay != null &&
                player.IsReplay;
        }

        public static bool IsReplaySelectionView(UIView view)
        {
            return view is UITeamSelect || view is UIPositionSelect;
        }
    }
}
