using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.UIElements;

namespace PuckReplayMod
{
    /// <summary>
    /// B1572 lookups. Singletons no longer expose Instance, player and puck
    /// lists live on registries, and UI panels are components on UIManager.
    /// </summary>
    internal static class PuckRefs
    {
        public static T Find<T>() where T : MonoBehaviour
        {
            Type type = typeof(T);
            while (type != null)
            {
                FieldInfo field = type.GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
                if (field != null)
                {
                    T found = field.GetValue(null) as T;
                    if (found != null)
                    {
                        return found;
                    }
                }

                type = type.BaseType;
            }

            return UnityEngine.Object.FindFirstObjectByType<T>();
        }

        public static T View<T>(UIManager manager) where T : UIView
        {
            return manager != null ? manager.GetComponent<T>() : null;
        }

        public static GameState ReadGameState(GameManager manager)
        {
            if (manager == null)
            {
                return default(GameState);
            }

            return new GameState
            {
                Phase = manager.Phase,
                Tick = manager.Tick,
                Period = manager.Period,
                BlueScore = manager.BlueScore,
                RedScore = manager.RedScore,
                IsOvertime = manager.IsOvertime
            };
        }

        public static void SetMouseRequired(bool isRequired)
        {
            UIState current = GlobalStateManager.UIState;
            GlobalStateManager.UIState = new UIState
            {
                IsMouseRequired = isRequired,
                IsGameInputBlocked = current.IsGameInputBlocked,
                IsClickClaimed = current.IsClickClaimed
            };
        }

        public static void ShowScore(UIAnnouncements announcements, PlayerTeam team, Player goalPlayer, Player assistPlayer, Player secondAssistPlayer)
        {
            Invoke(announcements, "ShowScore", team, goalPlayer, assistPlayer, secondAssistPlayer);
        }

        public static void HideScore(UIAnnouncements announcements)
        {
            Invoke(announcements, "HideScore");
        }

        public static void MarkViewDirty(UIView view)
        {
            Invoke(view, "MarkDirty");
        }

        public static void ForceHide(UIView view)
        {
            if (view == null || view.View == null)
            {
                return;
            }

            view.View.style.display = DisplayStyle.None;
        }

        public static void DespawnSpectator(Player player)
        {
            Invoke(player, "Server_DespawnSpectatorCamera");
        }

        public static void DespawnLivePucks()
        {
            EventManager.Trigger<PucksDespawnRequested>();
        }

        public static void SetNetwork(object owner, string fieldName, object value)
        {
            if (owner == null || value == null)
            {
                return;
            }

            FieldInfo field = owner.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            object variable = field != null ? field.GetValue(owner) : null;
            if (variable == null)
            {
                return;
            }

            PropertyInfo property = variable.GetType().GetProperty(
                "Value",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            if (property == null || !property.CanWrite)
            {
                return;
            }

            property.SetValue(variable, value);
        }

        public static int ObjectId(UnityEngine.Object target)
        {
            if (target == null)
            {
                return 0;
            }

            MethodInfo method = typeof(UnityEngine.Object).GetMethod("GetEntityId", BindingFlags.Instance | BindingFlags.Public);
            object id = method != null ? method.Invoke(target, null) : null;
            return id != null ? id.GetHashCode() : 0;
        }

        private static void Invoke(object target, string methodName, params object[] args)
        {
            if (target == null)
            {
                return;
            }

            MethodInfo method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null)
            {
                return;
            }

            method.Invoke(target, args);
        }
    }
}
