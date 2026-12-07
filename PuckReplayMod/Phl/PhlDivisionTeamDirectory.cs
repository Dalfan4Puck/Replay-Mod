using System;
using System.Collections.Generic;

namespace PuckReplayMod
{
    /// <summary>
    /// Current-season team names/logos from GET /api/team-kits?division=…
    /// Used to enrich catalog rows (S5 abbrevs, signup logos) without pulling jersey PNGs.
    /// </summary>
    internal sealed class PhlDivisionTeamDirectory
    {
        private readonly Dictionary<string, PhlTeamDirectoryEntry> byAbbrev =
            new Dictionary<string, PhlTeamDirectoryEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> aliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string Division { get; private set; }
        public string Season { get; private set; }

        public int TeamCount
        {
            get { return this.byAbbrev.Count; }
        }

        public IEnumerable<PhlTeamDirectoryEntry> Teams
        {
            get { return this.byAbbrev.Values; }
        }

        public static PhlDivisionTeamDirectory FromKitsResponse(string division, PhlTeamKitsResponse kits)
        {
            PhlDivisionTeamDirectory directory = new PhlDivisionTeamDirectory
            {
                Division = division,
                Season = kits != null ? kits.Season : null
            };

            if (kits == null)
            {
                return directory;
            }

            if (kits.AbbrevAliases != null)
            {
                foreach (KeyValuePair<string, string> alias in kits.AbbrevAliases)
                {
                    if (!string.IsNullOrEmpty(alias.Key) && !string.IsNullOrEmpty(alias.Value))
                    {
                        directory.aliases[alias.Key.Trim()] = alias.Value.Trim();
                    }
                }
            }

            if (kits.Teams != null)
            {
                foreach (KeyValuePair<string, PhlCatalogTeamEntry> pair in kits.Teams)
                {
                    if (string.IsNullOrEmpty(pair.Key) || pair.Value == null)
                    {
                        continue;
                    }

                    string abbrev = pair.Key.Trim().ToUpperInvariant();
                    directory.byAbbrev[abbrev] = new PhlTeamDirectoryEntry
                    {
                        Abbrev = abbrev,
                        Name = !string.IsNullOrEmpty(pair.Value.Name) ? pair.Value.Name.Trim() : abbrev,
                        LogoUrl = PreferRasterLogoUrl(pair.Value)
                    };
                }
            }

            // seasonLogos are S4 crest fallbacks — only fill gaps for abbrevs missing a teams[] logo.
            if (kits.SeasonLogos != null)
            {
                foreach (KeyValuePair<string, PhlSeasonLogoEntry> pair in kits.SeasonLogos)
                {
                    if (string.IsNullOrEmpty(pair.Key) || pair.Value == null)
                    {
                        continue;
                    }

                    string abbrev = pair.Key.Trim().ToUpperInvariant();
                    PhlTeamDirectoryEntry existing;
                    if (directory.byAbbrev.TryGetValue(abbrev, out existing))
                    {
                        if (string.IsNullOrEmpty(existing.LogoUrl))
                        {
                            existing.LogoUrl = PreferRasterLogoUrl(
                                pair.Value.LogoUrl,
                                pair.Value.LogoThumbUrl);
                        }

                        if (string.IsNullOrEmpty(existing.Name) || string.Equals(existing.Name, abbrev, StringComparison.Ordinal))
                        {
                            if (!string.IsNullOrEmpty(pair.Value.Name))
                            {
                                existing.Name = pair.Value.Name.Trim();
                            }
                        }

                        continue;
                    }

                    directory.byAbbrev[abbrev] = new PhlTeamDirectoryEntry
                    {
                        Abbrev = abbrev,
                        Name = !string.IsNullOrEmpty(pair.Value.Name) ? pair.Value.Name.Trim() : abbrev,
                        LogoUrl = PreferRasterLogoUrl(pair.Value.LogoUrl, pair.Value.LogoThumbUrl)
                    };
                }
            }

            return directory;
        }

        public bool TryGet(string abbrev, out PhlTeamDirectoryEntry entry)
        {
            entry = null;
            if (string.IsNullOrWhiteSpace(abbrev))
            {
                return false;
            }

            string key = abbrev.Trim();
            string canonical;
            if (this.aliases.TryGetValue(key, out canonical) && !string.IsNullOrEmpty(canonical))
            {
                key = canonical;
            }

            return this.byAbbrev.TryGetValue(key, out entry);
        }

        public void EnrichEntry(PhlLibraryEntry entry)
        {
            if (entry == null)
            {
                return;
            }

            this.EnrichSide(entry.HomeAbbrev, ref entry.HomeTeamName, ref entry.HomeLogoUrl);
            this.EnrichSide(entry.AwayAbbrev, ref entry.AwayTeamName, ref entry.AwayLogoUrl);
        }

        private void EnrichSide(string abbrev, ref string teamName, ref string logoUrl)
        {
            PhlTeamDirectoryEntry info;
            if (!this.TryGet(abbrev, out info) || info == null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(info.Name))
            {
                teamName = info.Name;
            }

            // Fill missing logos; also replace stale Season 4 thumbs when kits has an S5 signup logo.
            if (!string.IsNullOrEmpty(info.LogoUrl) &&
                (string.IsNullOrEmpty(logoUrl) || ShouldPreferDirectoryLogo(logoUrl, info.LogoUrl)))
            {
                logoUrl = info.LogoUrl;
            }
        }

        private static bool ShouldPreferDirectoryLogo(string catalogLogoUrl, string directoryLogoUrl)
        {
            if (string.IsNullOrEmpty(directoryLogoUrl))
            {
                return false;
            }

            bool directoryIsCurrentSeason = directoryLogoUrl.IndexOf("signup_logos/s5", StringComparison.OrdinalIgnoreCase) >= 0 ||
                directoryLogoUrl.IndexOf("Season%205", StringComparison.OrdinalIgnoreCase) >= 0 ||
                directoryLogoUrl.IndexOf("Season 5", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!directoryIsCurrentSeason)
            {
                return false;
            }

            bool catalogIsLegacyCrest = catalogLogoUrl.IndexOf("Season%204", StringComparison.OrdinalIgnoreCase) >= 0 ||
                catalogLogoUrl.IndexOf("Season 4", StringComparison.OrdinalIgnoreCase) >= 0;
            return catalogIsLegacyCrest;
        }

        private static string PreferRasterLogoUrl(PhlCatalogTeamEntry team)
        {
            if (team == null)
            {
                return null;
            }

            string fromSlots = null;
            if (team.LogoSlots != null)
            {
                for (int i = 0; i < team.LogoSlots.Count; i++)
                {
                    PhlTeamLogoSlot slot = team.LogoSlots[i];
                    if (slot == null || string.IsNullOrEmpty(slot.Url))
                    {
                        continue;
                    }

                    if (LooksLikeUnityDecodableImage(slot.Url))
                    {
                        return slot.Url;
                    }

                    if (fromSlots == null)
                    {
                        fromSlots = slot.Url;
                    }
                }
            }

            return PreferRasterLogoUrl(team.LogoUrl, team.LogoThumbUrl, fromSlots);
        }

        private static string PreferRasterLogoUrl(params string[] candidates)
        {
            string fallback = null;
            if (candidates == null)
            {
                return null;
            }

            for (int i = 0; i < candidates.Length; i++)
            {
                string url = candidates[i];
                if (string.IsNullOrEmpty(url))
                {
                    continue;
                }

                if (LooksLikeUnityDecodableImage(url))
                {
                    return url;
                }

                if (fallback == null)
                {
                    fallback = url;
                }
            }

            return fallback;
        }

        /// <summary>
        /// Unity Texture2D.LoadImage supports PNG/JPEG only — skip bare .webp when a PNG exists.
        /// </summary>
        private static bool LooksLikeUnityDecodableImage(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                return false;
            }

            string path = url;
            int query = path.IndexOf('?');
            if (query >= 0)
            {
                path = path.Substring(0, query);
            }

            return path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);
        }
    }

    internal sealed class PhlTeamDirectoryEntry
    {
        public string Abbrev;
        public string Name;
        public string LogoUrl;
    }
}
