using System;
using System.Text;
using Steamworks;

namespace PuckReplayMod
{
    /// <summary>
    /// One-shot Steam session tickets for phlstats AuthenticateUserTicket.
    /// Uses GetAuthSessionTicket (no WebAPI identity) so PHL_STEAM_TICKET_IDENTITY
    /// can stay unset and Puck's GetAuthTicketForWebApi("*") loop is untouched.
    /// Keep the handle alive until auth HTTP completes, then CancelTicket.
    /// </summary>
    internal static class PhlSteamTicketProvider
    {
        public static bool TryCreateSessionTicket(out string ticketHex, out HAuthTicket handle, out string error)
        {
            ticketHex = null;
            handle = HAuthTicket.Invalid;
            error = null;

            if (!SteamManager.IsInitialized)
            {
                error = "Steam is not initialized.";
                return false;
            }

            if (!SteamUser.BLoggedOn())
            {
                error = "Steam client is not logged on.";
                return false;
            }

            byte[] buffer = new byte[2048];
            SteamNetworkingIdentity identity = new SteamNetworkingIdentity();
            identity.SetSteamID(SteamUser.GetSteamID());

            uint ticketSize;
            try
            {
                handle = SteamUser.GetAuthSessionTicket(buffer, buffer.Length, out ticketSize, ref identity);
            }
            catch (Exception exception)
            {
                error = "Steam auth ticket request failed: " + exception.Message;
                handle = HAuthTicket.Invalid;
                return false;
            }

            if (handle == HAuthTicket.Invalid || ticketSize == 0U)
            {
                error = "Steam did not return an auth session ticket.";
                handle = HAuthTicket.Invalid;
                return false;
            }

            ticketHex = ToHex(buffer, (int)ticketSize);
            return !string.IsNullOrEmpty(ticketHex);
        }

        public static void CancelTicket(HAuthTicket handle)
        {
            if (handle == HAuthTicket.Invalid)
            {
                return;
            }

            try
            {
                SteamUser.CancelAuthTicket(handle);
            }
            catch (Exception exception)
            {
                ReplayModLog.Warning("Failed to cancel Steam auth ticket: " + exception.Message);
            }
        }

        private static string ToHex(byte[] buffer, int length)
        {
            if (buffer == null || length <= 0)
            {
                return null;
            }

            StringBuilder builder = new StringBuilder(length * 2);
            for (int i = 0; i < length; i++)
            {
                builder.Append(buffer[i].ToString("x2"));
            }

            return builder.ToString();
        }
    }
}
