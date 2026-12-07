using UnityEngine;

namespace PuckReplayMod
{
    /// <summary>
    /// In-memory photo-mode FOV override. Never writes SettingsManager / PlayerPrefs.
    /// Playback camera code must call <see cref="ResolveFieldOfView"/> each frame while active.
    /// </summary>
    internal static class ReplayPhotoMode
    {
        public const float FieldOfView = 35f;

        public static bool IsActive { get; private set; }

        public static void SetActive(bool active)
        {
            if (IsActive == active)
            {
                return;
            }

            IsActive = active;
            ApplyToActiveCamera();
        }

        public static void ForceExit()
        {
            if (!IsActive)
            {
                return;
            }

            IsActive = false;
            ApplyToActiveCamera();
        }

        public static float ResolveFieldOfView(float normalFov)
        {
            return IsActive ? FieldOfView : normalFov;
        }

        public static void ApplyToActiveCamera()
        {
            Camera camera = PhlScreenshotCapture.FindActiveReplayCamera();
            if (camera == null)
            {
                return;
            }

            if (IsActive)
            {
                camera.fieldOfView = FieldOfView;
                return;
            }

            // Best-effort restore; first-person playback will overwrite with its own FOV next tick.
            try
            {
                camera.fieldOfView = SettingsManager.Fov;
            }
            catch
            {
            }
        }
    }
}
