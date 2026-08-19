using System.Collections.Generic;
using UnityEngine;

namespace PuckReplayMod
{
    internal static class ReplayContactCapture
    {
        private static readonly List<PuckContactPayload> PendingContacts = new List<PuckContactPayload>(8);
        private static readonly List<PuckCarrierPayload> PendingCarriers = new List<PuckCarrierPayload>(4);
        private static readonly Dictionary<ulong, ulong> LastCarrierByPuck = new Dictionary<ulong, ulong>();
        private static int sessionCount;

        public static void BeginSession()
        {
            sessionCount++;
            if (sessionCount == 1)
            {
                PendingContacts.Clear();
                PendingCarriers.Clear();
                LastCarrierByPuck.Clear();
            }
        }

        public static void EndSession()
        {
            sessionCount = sessionCount > 0 ? sessionCount - 1 : 0;
            if (sessionCount == 0)
            {
                PendingContacts.Clear();
                PendingCarriers.Clear();
                LastCarrierByPuck.Clear();
            }
        }

        public static bool IsEnabled
        {
            get
            {
                return sessionCount > 0 && !ReplayInputBlocker.IsPlaybackActive();
            }
        }

        public static void NotifyCollision(Puck puck, Collision collision, bool isEnter)
        {
            if (!IsEnabled || puck == null || collision == null || collision.gameObject == null)
            {
                return;
            }

            if (puck.IsReplay != null && puck.IsReplay.Value)
            {
                return;
            }

            bool isStick;
            ulong ownerClientId;
            if (!TryResolvePlayerContact(collision.gameObject, out ownerClientId, out isStick))
            {
                return;
            }

            Vector3 contactPoint = puck.transform.position;
            if (collision.contactCount > 0)
            {
                contactPoint = collision.GetContact(0).point;
            }

            PendingContacts.Add(new PuckContactPayload
            {
                PuckNetworkObjectId = puck.NetworkObjectId,
                OwnerClientId = ownerClientId,
                IsStick = isStick,
                IsEnter = isEnter,
                ContactPoint = Vector3Dto.From(contactPoint),
                Impulse = Vector3Dto.From(collision.impulse),
                RelativeVelocity = Vector3Dto.From(collision.relativeVelocity)
            });

            if (isStick)
            {
                UpdateCarrier(puck.NetworkObjectId, ownerClientId, isEnter);
            }
        }

        public static void Drain(List<PuckContactPayload> contacts, List<PuckCarrierPayload> carriers)
        {
            contacts.Clear();
            carriers.Clear();
            if (PendingContacts.Count > 0)
            {
                contacts.AddRange(PendingContacts);
                PendingContacts.Clear();
            }

            if (PendingCarriers.Count > 0)
            {
                carriers.AddRange(PendingCarriers);
                PendingCarriers.Clear();
            }
        }

        private static void UpdateCarrier(ulong puckNetworkObjectId, ulong ownerClientId, bool isEnter)
        {
            ulong previous;
            LastCarrierByPuck.TryGetValue(puckNetworkObjectId, out previous);
            ulong next = isEnter ? ownerClientId : previous;
            if (!isEnter)
            {
                if (previous != ownerClientId)
                {
                    return;
                }

                next = 0UL;
            }

            if (previous == next)
            {
                return;
            }

            LastCarrierByPuck[puckNetworkObjectId] = next;
            PendingCarriers.Add(new PuckCarrierPayload
            {
                PuckNetworkObjectId = puckNetworkObjectId,
                OwnerClientId = next
            });
        }

        private static bool TryResolvePlayerContact(GameObject hit, out ulong ownerClientId, out bool isStick)
        {
            ownerClientId = 0UL;
            isStick = false;
            Stick stick = hit.GetComponentInParent<Stick>();
            if (stick != null)
            {
                if (stick.Player != null && stick.Player.IsReplay != null && stick.Player.IsReplay.Value)
                {
                    return false;
                }

                ownerClientId = stick.OwnerClientId;
                isStick = true;
                return true;
            }

            PlayerBody body = hit.GetComponentInParent<PlayerBody>();
            if (body == null)
            {
                return false;
            }

            if (body.Player != null && body.Player.IsReplay != null && body.Player.IsReplay.Value)
            {
                return false;
            }

            ownerClientId = body.OwnerClientId;
            return true;
        }
    }
}
