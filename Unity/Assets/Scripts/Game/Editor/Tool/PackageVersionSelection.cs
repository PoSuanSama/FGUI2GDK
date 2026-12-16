namespace Game.Editor
{
    /// <summary>
    /// Picks the newest stable version from UPM's ascending compatible-version list.
    /// Prerelease-only releases are deliberately not selected.
    /// </summary>
    internal static class PackageVersionSelection
    {
        public static string SelectLatestStable(string[] compatibleVersions, string latestCompatible)
        {
            if (compatibleVersions != null)
            {
                for (int i = compatibleVersions.Length - 1; i >= 0; i--)
                {
                    string version = compatibleVersions[i];
                    if (IsStable(version))
                    {
                        return version;
                    }
                }
            }

            return IsStable(latestCompatible) ? latestCompatible : null;
        }

        internal static bool IsStable(string version)
        {
            if (string.IsNullOrEmpty(version))
            {
                return false;
            }

            int prereleaseIndex = version.IndexOf('-');
            int metadataIndex = version.IndexOf('+');
            return prereleaseIndex < 0 || (metadataIndex >= 0 && prereleaseIndex > metadataIndex);
        }
    }
}
