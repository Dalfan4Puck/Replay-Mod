using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace PuckReplayMod
{
    internal sealed class PhlAuthResponse
    {
        [JsonProperty("ok")]
        public bool Ok;

        [JsonProperty("token")]
        public string Token;

        [JsonProperty("tokenType")]
        public string TokenType;

        [JsonProperty("expiresIn")]
        public int ExpiresIn;

        [JsonProperty("expiresAt")]
        public string ExpiresAt;

        [JsonProperty("steamId")]
        public string SteamId;

        [JsonProperty("isPremium")]
        public bool IsPremium;

        [JsonProperty("error")]
        public string Error;
    }

    internal sealed class PhlMeResponse
    {
        [JsonProperty("ok")]
        public bool Ok;

        [JsonProperty("steamId")]
        public string SteamId;

        [JsonProperty("username")]
        public string Username;

        [JsonProperty("isPremium")]
        public bool IsPremium;

        [JsonProperty("error")]
        public string Error;
    }

    internal sealed class PhlPhotoPlayerTag
    {
        [JsonProperty("steamId")]
        public string SteamId;

        [JsonProperty("username")]
        public string Username;

        /// <summary>Puck side during the shot: Blue or Red.</summary>
        [JsonProperty("team")]
        public string Team;

        /// <summary>PHL abbrev when known (e.g. MTL). Used with steamId for gallery slots.</summary>
        [JsonProperty("teamAbbrev")]
        public string TeamAbbrev;

        /// <summary>Full team name when known (e.g. Montreal Mist).</summary>
        [JsonProperty("teamName")]
        public string TeamName;

        [JsonProperty("number")]
        public int Number;

        /// <summary>Distance from camera to player body when tagged, in meters.</summary>
        [JsonProperty("distanceMeters")]
        public float DistanceMeters;
    }

    internal sealed class PhlPhotoUploadResponse
    {
        [JsonProperty("ok")]
        public bool Ok;

        [JsonProperty("photoId")]
        public string PhotoId;

        [JsonProperty("url")]
        public string Url;

        [JsonProperty("error")]
        public string Error;
    }

    internal sealed class PhlResolveResponse
    {
        [JsonProperty("url")]
        public string Url;

        [JsonProperty("expiresAt")]
        public string ExpiresAt;

        [JsonProperty("filename")]
        public string Filename;

        [JsonProperty("sizeBytes")]
        public long? SizeBytes;

        [JsonProperty("replayId")]
        public string ReplayId;

        [JsonProperty("division")]
        public string Division;

        [JsonProperty("gameReferenceId")]
        public string GameReferenceId;

        [JsonProperty("error")]
        public string Error;

        [JsonProperty("premiumUrl")]
        public string PremiumUrl;
    }

    internal sealed class PhlDivisionManifest
    {
        [JsonProperty("division")]
        public string Division;

        [JsonProperty("label")]
        public string Label;

        [JsonProperty("categories")]
        public List<PhlManifestCategory> Categories;

        [JsonProperty("files")]
        public List<PhlManifestFile> Files;

        /// <summary>True when the request was authenticated so per-file <c>mine</c> flags are meaningful.</summary>
        [JsonProperty("mineAvailable")]
        public bool MineAvailable;

        [JsonProperty("hasMore")]
        public bool? HasMore;

        [JsonProperty("total")]
        public int? Total;
    }

    internal sealed class PhlManifestCategory
    {
        [JsonProperty("id")]
        public string Id;

        [JsonProperty("label")]
        public string Label;

        [JsonProperty("count")]
        public int Count;
    }

    internal sealed class PhlManifestFile
    {
        [JsonProperty("label")]
        public string Label;

        [JsonProperty("gameId")]
        public string GameId;

        [JsonProperty("gameID")]
        private string GameIdLegacy
        {
            set
            {
                if (!string.IsNullOrEmpty(value) && string.IsNullOrEmpty(this.GameId))
                {
                    this.GameId = value;
                }
            }
        }

        [JsonProperty("gameDate")]
        public string GameDate;

        [JsonProperty("team1")]
        public string Team1;

        [JsonProperty("team2")]
        public string Team2;

        [JsonProperty("gameNumber")]
        public int? GameNumber;

        [JsonProperty("week")]
        public int? Week;

        [JsonProperty("day")]
        public int? Day;

        [JsonProperty("round")]
        public int? Round;

        [JsonProperty("awayAbbrev")]
        public string AwayAbbrev;

        [JsonProperty("homeAbbrev")]
        public string HomeAbbrev;

        [JsonProperty("homeLogo")]
        public string HomeLogo;

        [JsonProperty("awayLogo")]
        public string AwayLogo;

        [JsonProperty("homeLogoUrl")]
        public string HomeLogoUrl;

        [JsonProperty("awayLogoUrl")]
        public string AwayLogoUrl;

        /// <summary>Optional catalog season ("4" / "5"). Omitted on older payloads.</summary>
        [JsonProperty("season")]
        public string Season;

        [JsonProperty("awayScore")]
        public int? AwayScore;

        [JsonProperty("homeScore")]
        public int? HomeScore;

        [JsonProperty("redScore")]
        public int? RedScore;

        [JsonProperty("blueScore")]
        public int? BlueScore;

        [JsonProperty("available")]
        public bool? Available;

        [JsonProperty("path")]
        public string Path;

        [JsonProperty("filename")]
        public string Filename;

        [JsonProperty("replayId")]
        public string ReplayId;

        [JsonProperty("sizeMb")]
        public double? SizeMb;

        [JsonProperty("queue")]
        public string Queue;

        [JsonProperty("queueLabel")]
        public string QueueLabel;

        [JsonProperty("duration")]
        public string Duration;

        [JsonProperty("mine")]
        public bool Mine;

        /// <summary>Optional roster steam IDs when the API includes them for client-side filtering.</summary>
        [JsonProperty("steamIds")]
        public List<string> SteamIds;

        [JsonProperty("homeKit")]
        public PhlTeamKit HomeKit;

        [JsonProperty("awayKit")]
        public PhlTeamKit AwayKit;

        [JsonProperty("blueAbbrev")]
        public string BlueAbbrev;

        [JsonProperty("redAbbrev")]
        public string RedAbbrev;

        [JsonProperty("blueKit")]
        public PhlTeamKit BlueKit;

        [JsonProperty("redKit")]
        public PhlTeamKit RedKit;

        /// <summary>Optional nested form: { abbrev, name, side, variant, kit }.</summary>
        [JsonProperty("blue")]
        public PhlReplayTeamAssignment Blue;

        [JsonProperty("red")]
        public PhlReplayTeamAssignment Red;

        [JsonProperty("teams")]
        public List<PhlReplayTeamAssignment> Teams;

        /// <summary>home/away → Blue/Red, e.g. { "home": "Blue", "away": "Red" }.</summary>
        [JsonProperty("sides")]
        public PhlJerseyTeamMapping Sides;

        [JsonProperty("jerseyAssets")]
        public List<PhlJerseyAsset> JerseyAssets;
    }

    internal sealed class PhlTeamKit
    {
        [JsonProperty("teamAbbrev")]
        public string TeamAbbrev;

        [JsonProperty("variant")]
        public string Variant;

        [JsonProperty("logoUrl")]
        public string LogoUrl;

        [JsonProperty("logoThumbUrl")]
        public string LogoThumbUrl;

        [JsonProperty("skater")]
        public PhlKitRoleTextures Skater;

        [JsonProperty("goalie")]
        public PhlKitRoleTextures Goalie;
    }

    internal sealed class PhlKitRoleTextures
    {
        [JsonProperty("torso")]
        public PhlKitTextureRef Torso;

        [JsonProperty("groin")]
        public PhlKitTextureRef Groin;
    }

    internal sealed class PhlKitTextureRef
    {
        [JsonProperty("assetId")]
        public string AssetId;

        [JsonProperty("id")]
        public string Id;

        public string ResolvedId
        {
            get
            {
                if (!string.IsNullOrEmpty(this.AssetId))
                {
                    return this.AssetId;
                }

                return this.Id;
            }
        }
    }

    internal sealed class PhlJerseyAsset
    {
        [JsonProperty("id")]
        public string Id;

        [JsonProperty("assetId")]
        public string AssetId;

        [JsonProperty("name")]
        public string Name;

        [JsonProperty("type")]
        public string Type;

        [JsonProperty("url")]
        public string Url;

        [JsonProperty("sha256")]
        public string Sha256;

        public string ResolvedId
        {
            get
            {
                if (!string.IsNullOrEmpty(this.Id))
                {
                    return this.Id;
                }

                return this.AssetId;
            }
        }
    }

    internal sealed class PhlReplayJerseysResponse
    {
        [JsonProperty("ok")]
        public bool Ok;

        [JsonProperty("replayId")]
        public string ReplayId;

        [JsonProperty("error")]
        public string Error;

        [JsonProperty("mapping")]
        public PhlJerseyTeamMapping Mapping;

        [JsonProperty("home")]
        public PhlReplayJerseySide Home;

        [JsonProperty("away")]
        public PhlReplayJerseySide Away;

        [JsonProperty("homeKit")]
        public PhlTeamKit HomeKit;

        [JsonProperty("awayKit")]
        public PhlTeamKit AwayKit;

        [JsonProperty("blueAbbrev")]
        public string BlueAbbrev;

        [JsonProperty("redAbbrev")]
        public string RedAbbrev;

        [JsonProperty("blueKit")]
        public PhlTeamKit BlueKit;

        [JsonProperty("redKit")]
        public PhlTeamKit RedKit;

        [JsonProperty("blue")]
        public PhlReplayTeamAssignment Blue;

        [JsonProperty("red")]
        public PhlReplayTeamAssignment Red;

        [JsonProperty("teams")]
        public List<PhlReplayTeamAssignment> Teams;

        [JsonProperty("sides")]
        public PhlJerseyTeamMapping Sides;

        [JsonProperty("assets")]
        public List<PhlJerseyAsset> Assets;

        [JsonProperty("jerseyAssets")]
        public List<PhlJerseyAsset> JerseyAssets;
    }

    internal sealed class PhlJerseyTeamMapping
    {
        [JsonProperty("home")]
        public string Home;

        [JsonProperty("away")]
        public string Away;
    }

    /// <summary>
    /// One team's identity on a Puck side for a specific replay.
    /// <c>side</c> is Blue/Red; <c>variant</c> is that team's home/away jersey set.
    /// </summary>
    internal sealed class PhlReplayTeamAssignment
    {
        [JsonProperty("abbrev")]
        public string Abbrev;

        [JsonProperty("name")]
        public string Name;

        [JsonProperty("side")]
        public string Side;

        [JsonProperty("variant")]
        public string Variant;

        [JsonProperty("kit")]
        public PhlTeamKit Kit;
    }

    internal sealed class PhlReplayJerseySide
    {
        [JsonProperty("abbrev")]
        public string Abbrev;

        [JsonProperty("kit")]
        public PhlTeamKit Kit;
    }

    /// <summary>
    /// One team's home/away kit variants from GET /api/team-kits <c>teams</c>.
    /// Nested objects only carry skater/goalie texture refs (no teamAbbrev/variant).
    /// S5 seated teams also expose top-level logoUrl / logoThumbUrl / logoSlots.
    /// </summary>
    internal sealed class PhlCatalogTeamEntry
    {
        [JsonProperty("name")]
        public string Name;

        [JsonProperty("division")]
        public string Division;

        [JsonProperty("trlName")]
        public string TrlName;

        [JsonProperty("logoUrl")]
        public string LogoUrl;

        [JsonProperty("logoThumbUrl")]
        public string LogoThumbUrl;

        [JsonProperty("leagueLogoUrl")]
        public string LeagueLogoUrl;

        [JsonProperty("leagueLogoThumbUrl")]
        public string LeagueLogoThumbUrl;

        [JsonProperty("logoSlots")]
        public List<PhlTeamLogoSlot> LogoSlots;

        [JsonProperty("home")]
        public PhlTeamKit Home;

        [JsonProperty("away")]
        public PhlTeamKit Away;
    }

    internal sealed class PhlTeamLogoSlot
    {
        [JsonProperty("slot")]
        public int? Slot;

        [JsonProperty("url")]
        public string Url;
    }

    internal sealed class PhlTeamKitsResponse
    {
        [JsonProperty("ok")]
        public bool Ok;

        [JsonProperty("error")]
        public string Error;

        /// <summary>API may return season as number or string ("4" / "5").</summary>
        [JsonProperty("season")]
        public string Season;

        [JsonProperty("league")]
        public string League;

        [JsonProperty("division")]
        public string Division;

        [JsonProperty("kits")]
        public List<PhlTeamKit> Kits;

        /// <summary>Production catalog: abbrev → home/away variants + display logos.</summary>
        [JsonProperty("teams")]
        public Dictionary<string, PhlCatalogTeamEntry> Teams;

        /// <summary>Production catalog: assetId → metadata (url, sha256, type).</summary>
        [JsonProperty("assets")]
        public Dictionary<string, PhlJerseyAsset> Assets;

        [JsonProperty("abbrevAliases")]
        public Dictionary<string, string> AbbrevAliases;

        [JsonProperty("seasonLogos")]
        public Dictionary<string, PhlSeasonLogoEntry> SeasonLogos;
    }

    internal sealed class PhlSeasonLogoEntry
    {
        [JsonProperty("key")]
        public string Key;

        [JsonProperty("name")]
        public string Name;

        [JsonProperty("logoUrl")]
        public string LogoUrl;

        [JsonProperty("logoThumbUrl")]
        public string LogoThumbUrl;
    }

    internal sealed class PhlReskinSyncManifest
    {
        [JsonProperty("version")]
        public string Version;

        [JsonProperty("assets")]
        public List<PhlJerseyAsset> Assets;
    }

    internal sealed class PhlLibraryGroup
    {
        public string Id;
        public string Label;
        public string Division;
        public bool RequiresPremium;
        public readonly List<PhlLibraryGroup> Children = new List<PhlLibraryGroup>();
        public readonly List<PhlLibraryEntry> Entries = new List<PhlLibraryEntry>();

        public int CountEntries()
        {
            int total = this.Entries.Count;
            for (int i = 0; i < this.Children.Count; i++)
            {
                total += this.Children[i].CountEntries();
            }

            return total;
        }
    }

    internal sealed class PhlLibraryEntry
    {
        public string Key;
        public string Division;
        public string Label;
        public string Detail;
        public string Path;
        public string ReplayId;
        public string GameId;
        public string Filename;
        public double? SizeMb;
        public bool RequiresPremium;
        public bool Available;
        public bool Mine;
        public List<string> SteamIds;
        public string HomeAbbrev;
        public string AwayAbbrev;
        public string HomeTeamName;
        public string AwayTeamName;
        public string HomeLogoUrl;
        public string AwayLogoUrl;
        public string Season;
        public string GameDate;
        public int? Week;
        public int? Day;
        public string BlueAbbrev;
        public string RedAbbrev;
        public PhlTeamKit HomeKit;
        public PhlTeamKit AwayKit;
        public PhlTeamKit BlueKit;
        public PhlTeamKit RedKit;
        public PhlReplayTeamAssignment Blue;
        public PhlReplayTeamAssignment Red;
        public List<PhlReplayTeamAssignment> Teams;
        public PhlJerseyTeamMapping Sides;
        public List<PhlJerseyAsset> JerseyAssets;
    }

    internal enum PhlAuthState
    {
        SignedOut = 0,
        Authenticating = 1,
        SignedIn = 2,
        Failed = 3
    }
}
