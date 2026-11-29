using System.IO;

namespace RSSBalancer
{
    /// <summary>Ścieżki moda: GameData/RSSBalancer i jego PluginData (ustawienia, programy, dzienniki, grafika).</summary>
    public static class Paths
    {
        /// <summary>GameData/RSSBalancer</summary>
        public static string Mod { get { return Path.Combine(Path.Combine(KSPUtil.ApplicationRootPath, "GameData"), "RSSBalancer"); } }

        /// <summary>GameData/RSSBalancer/PluginData</summary>
        public static string PluginData { get { return Path.Combine(Mod, "PluginData"); } }

        /// <summary>Plik albo folder w PluginData, np. Paths.InPluginData("Logs").</summary>
        public static string InPluginData(string name) { return Path.Combine(PluginData, name); }
    }
}
