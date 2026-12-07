using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PuckReplayMod
{
    public class PuckReplayModInit : IPuckPlugin
    {
        private static readonly Harmony Harmony = new Harmony(ReplayModConstants.ModGuid);
        private static bool isEnabled;

        public bool OnEnable()
        {
            try
            {
                if (isEnabled)
                {
                    ReplayModLog.Warning("OnEnable called while already enabled; skipping.");
                    return true;
                }

                ReplayModLog.Info("Enabling...");
                if (!Puck1235ReplayAdapter.IsCompatible)
                {
                    ReplayModLog.Warning("Native replay playback is unavailable for this Puck build: " + Puck1235ReplayAdapter.CompatibilityError);
                }

                ReplayModController.Create();
                Harmony.PatchAll(Assembly.GetExecutingAssembly());
                isEnabled = true;
                ReplayModLog.Info("Enabled.");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                try
                {
                    SafeDisable();
                }
                catch (Exception disableException)
                {
                    Debug.LogException(disableException);
                }

                return false;
            }
        }

        public bool OnDisable()
        {
            try
            {
                ReplayModLog.Info("Disabling...");
                SafeDisable();
                ReplayModLog.Info("Disabled.");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
        }

        private static void SafeDisable()
        {
            // Tear down runtime first so patches are not needed during cleanup
            // (stop playback, restore skybox/UI, unsubscribe events).
            try
            {
                ReplayModController.ShutdownAndDestroy();
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Runtime shutdown failed during disable: " + exception.Message);
                try
                {
                    ReplayModController.DestroyInstance();
                }
                catch
                {
                }
            }

            try
            {
                Harmony.UnpatchSelf();
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Harmony.UnpatchSelf failed: " + exception.Message);
            }

            // Belt-and-suspenders: remove any leftover patches tagged with our id.
            try
            {
                HarmonyLib.Harmony.UnpatchID(ReplayModConstants.ModGuid);
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Harmony.UnpatchID failed: " + exception.Message);
            }

            try
            {
                ReplayGoaliePadCapture.ClearAll();
            }
            catch
            {
            }

            try
            {
                ReplayUiTools.ClearHoverTooltip();
            }
            catch
            {
            }

            isEnabled = false;
        }
    }
}
