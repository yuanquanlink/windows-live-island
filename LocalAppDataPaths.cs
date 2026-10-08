using Windows.ApplicationModel;
using System.IO;

namespace LiveIsland.Probe;

internal static class LocalAppDataPaths
{
    public static string DataDirectory
    {
        get
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            try
            {
                var familyName = Package.Current.Id.FamilyName;
                if (!string.IsNullOrWhiteSpace(familyName))
                {
                    return Path.Combine(local, "Packages", familyName, "LocalCache", "Local", "LiveIslandProbe");
                }
            }
            catch (Exception)
            {
                // Package identity is not available for an unpackaged development run.
            }

            return Path.Combine(local, "LiveIslandProbe");
        }
    }
}
