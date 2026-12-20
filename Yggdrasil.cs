using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Jotunn;
using Jotunn.Entities;
using Jotunn.Managers;
using Jotunn.Utils;
using UnityEngine;

namespace Yggdrasil
{
    /// <summary>
    /// Makes the vanilla world tree (the sky-layer mesh _Environment/YggdrasilBranch/branch) solid,
    /// hides its coarse leaf cards and thin shoots near the player, and lets players stay "outdoors"
    /// up to the top of the tree. See DESIGN.md.
    /// </summary>
    [BepInPlugin(PluginGUID, PluginName, PluginVersion)]
    [BepInDependency(Main.ModGuid)]
    [NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
    public class YggdrasilPlugin : BaseUnityPlugin
    {
        public const string PluginGUID = "com.lailoken.yggdrasil";
        public const string PluginName = "Yggdrasil";
        public const string PluginVersion = "1.1.0";

        /// <summary>Vanilla counts everything above 3000 m as "inside a dungeon" (dungeons sit ~5000 m above
        /// their entrance). The tree reaches 4645 m, so we move that line up to here.</summary>
        internal const float InteriorHeight = 4800f;

        /// <summary>Above the clouds: clear weather, no haze, no biome sounds, and cold.</summary>
        internal const float AboveClouds = 420f;
        /// <summary>Below this the tree looks plain vanilla (no shoots, branch-top plants or spawns),
        /// unless you're on or near the tree.</summary>
        internal const float FancyAbove = 2000f;
        /// <summary>Whether the full tree (shoots, branch-top plants, spawns) is shown right now; see TreeLook.</summary>
        internal static bool Fancy = true;

        /// <summary>Freezing (not just cold) from here up.</summary>
        internal const float FreezingAbove = 1000f;

        /// <summary>The giant shoots show as far as the game would draw a normal Mistlands shoot with the player's
        /// draw-distance setting (LOD bias); beyond that the tree's original flat leaves show instead.</summary>
        internal static float ShootDrawDistance
        {
            get
            {
                var cam = GameCamera.instance != null ? GameCamera.instance.GetComponent<Camera>() : null;
                float far = cam != null ? cam.farClipPlane : 20000f;
                if (ShootGrower.NormalSize <= 0f || ShootGrower.NormalCullHeight <= 0f || cam == null) return far;
                float d = ShootGrower.NormalSize * QualitySettings.lodBias / (ShootGrower.NormalCullHeight * 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
                return Mathf.Min(d, far);
            }
        }

        internal static YggdrasilPlugin Instance;
        internal static BepInEx.Logging.ManualLogSource Log;
        internal static ConfigEntry<bool> SolidTree;
        internal static ConfigEntry<float> FineThickness;
        /// <summary>For testing: devcommands and debugmode on at world start, only when a file named
        /// "yggdrasil.dev" exists in BepInEx/config (the test profile has one; players don't).</summary>
        internal static bool AutoDev => System.IO.File.Exists(System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "yggdrasil.dev"));
        internal static ConfigEntry<float> NoExploreAbove;
        internal static ConfigEntry<float> WindyDayChance;
        internal static ConfigEntry<bool> ShootsEnabled;
        internal static ConfigEntry<int> MaxShoots;
        internal static ConfigEntry<float> MinShootScale;
        internal static ConfigEntry<float> TipThickness;
        internal static ConfigEntry<float> GroundClearance;
        internal static ConfigEntry<bool> TreeBarkOnShoots;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            var admin = new ConfigurationManagerAttributes { IsAdminOnly = true };
            SolidTree = Config.Bind("General", "SolidTree", true,
                new ConfigDescription("Make the world tree solid, so it can be walked and built on. Takes effect on the next world load.", null, admin));
            FineThickness = Config.Bind("General", "ThinShootThickness", 0f,
                new ConfigDescription("Parts of the tree thinner than this (metres) count as thin shoots: they are hidden near the player and are not solid. 0 = keep all bark solid. Takes effect on the next world load (or ygg_fine).",
                    new AcceptableValueRange<float>(0f, 500f), new ConfigurationManagerAttributes { IsAdminOnly = true }));
            ShootsEnabled = Config.Bind("Shoots", "Enabled", true,
                new ConfigDescription("Grow real (giant) Mistlands shoots where the tree's flat leaf cards and branch tips are. Takes effect on the next world load (or ygg_fine).", null, admin));
            MaxShoots = Config.Bind("Shoots", "MaxShoots", 3000,
                new ConfigDescription("Most shoots grown in all (the fixed ones at leaf cards and tips come first, then the random ones branching off them).",
                    new AcceptableValueRange<int>(0, 20000), new ConfigurationManagerAttributes { IsAdminOnly = true }));
            MinShootScale = Config.Bind("Shoots", "MinShootScale", 2f,
                new ConfigDescription("Smallest random shoot, as a multiple of a normal Mistlands shoot (about 30 m tall). Smaller = more, finer branching.",
                    new AcceptableValueRange<float>(1f, 50f), new ConfigurationManagerAttributes { IsAdminOnly = true }));
            TipThickness = Config.Bind("Shoots", "TipThickness", 30f,
                new ConfigDescription("Branch ends thinner than this (metres) are covered with a shoot.",
                    new AcceptableValueRange<float>(0f, 200f), new ConfigurationManagerAttributes { IsAdminOnly = true }));
            WindyDayChance = Config.Bind("Sound", "WindyDayChance", 0.6f,
                new ConfigDescription("Up high, each day is either windy (like a clear day in the mountains) or quiet. Chance of a windy one.",
                    new AcceptableValueRange<float>(0f, 1f), new ConfigurationManagerAttributes { IsAdminOnly = true }));
            NoExploreAbove = Config.Bind("General", "NoMapExploreAbove", 2000f,
                new ConfigDescription("Above this height (metres) walking around doesn't reveal the map below you, and marked places down there (traders and other sites) " +
                                      "that come into range while you're up there stay off the map until you pass them on the ground. 0 = off.",
                    new AcceptableValueRange<float>(0f, 5000f), new ConfigurationManagerAttributes { IsAdminOnly = true }));
            GroundClearance = Config.Bind("Shoots", "GroundClearance", 300f,
                new ConfigDescription("No shoot reaches lower than this many metres above the ground or sea: big ones are shrunk to fit, small random ones left out.",
                    new AcceptableValueRange<float>(0f, 2000f), new ConfigurationManagerAttributes { IsAdminOnly = true }));
            TreeBarkOnShoots = Config.Bind("Shoots", "WorldTreeBark", true,
                new ConfigDescription("Give the shoot trunks the world tree's own bark (off = the Mistlands shoot bark). Takes effect on the next world load (or ygg_fine).", null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
            // All settings are admin-only and synced from the server by Jötunn (server is master). If the synced values
            // change what the tree looks like or where it is solid, rebuild it so every player has the same tree.
            SynchronizationManager.OnConfigurationSynchronized += (s, e) => RebuildIfChanged();

            CommandManager.Instance.AddConsoleCommand(new TeleportCommand());
            CommandManager.Instance.AddConsoleCommand(new InfoCommand());
            CommandManager.Instance.AddConsoleCommand(new FineCommand());
            CommandManager.Instance.AddConsoleCommand(new CullCommand());
            CommandManager.Instance.AddConsoleCommand(new CleanCommand());
            CommandManager.Instance.AddConsoleCommand(new ForestCommand());
            CommandManager.Instance.AddConsoleCommand(new TowersCommand());
            CommandManager.Instance.AddConsoleCommand(new EagleCommand());
            CommandManager.Instance.AddConsoleCommand(new PowerCommand());
            CommandManager.Instance.AddConsoleCommand(new MapResetCommand());
            Eagle.Register();
            gameObject.AddComponent<TreeSpawner>();
            gameObject.AddComponent<TreeLook>();
            gameObject.AddComponent<TreeDiscovery>();

            new Harmony(PluginGUID).PatchAll();
            Log.LogInfo($"{PluginName} {PluginVersion} loaded");
        }

        private static System.Collections.IEnumerator GodWhenReady()
        {
            while (Player.m_localPlayer == null) yield return new WaitForSeconds(1f);
            Player.m_localPlayer.SetGodMode(true);
        }

        [HarmonyPatch(typeof(Game), "Start")]
        private static class GameStartPatch
        {
            private static void Postfix()
            {
                if (AutoDev)
                {
                    Terminal.m_cheat = true;
                    Player.m_debugMode = true;
                    Log.LogInfo("Development: devcommands, debugmode and god mode on");
                    Instance.StartCoroutine(GodWhenReady());
                }
                if (SolidTree.Value)
                    Instance.StartCoroutine(Instance.BuildWhenReady());
            }
        }

        // The interior check is patched at all three entry points: a tiny method like this may be inlined by
        // the JIT into callers of one overload, so patching only the innermost one might not reach them all.
        [HarmonyPatch(typeof(Character), nameof(Character.InInterior), typeof(Vector3))]
        private static class InteriorPosPatch
        {
            private static bool Prefix(Vector3 position, ref bool __result) { __result = position.y > InteriorHeight; return false; }
        }

        [HarmonyPatch(typeof(Character), nameof(Character.InInterior), typeof(Transform))]
        private static class InteriorTransformPatch
        {
            private static bool Prefix(Transform me, ref bool __result) { __result = me.position.y > InteriorHeight; return false; }
        }

        [HarmonyPatch(typeof(Character), nameof(Character.InInterior), new System.Type[0])]
        private static class InteriorSelfPatch
        {
            private static bool Prefix(Character __instance, ref bool __result) { __result = __instance.transform.position.y > InteriorHeight; return false; }
        }

        // Above the clouds the sky is clear. Same effect as the "env Clear" dev command, but only while the
        // player is high up; an "env" set by hand still wins.
        [HarmonyPatch(typeof(EnvMan), "GetEnvironmentOverride")]
        private static class ClearSkiesPatch
        {
            private static bool Prefix(EnvMan __instance, ref string __result)
            {
                float h = AboveClouds;
                var p = Player.m_localPlayer;
                if (h <= 0f || p == null || !string.IsNullOrEmpty(__instance.m_debugEnv) || p.transform.position.y <= h)
                    return true;
                __result = "Clear";
                return false;
            }
        }

        // High in the tree you shouldn't uncover the map of the ground far below.
        [HarmonyPatch(typeof(Minimap), "UpdateExplore")]
        private static class NoExplorePatch
        {
            private static bool Prefix(Player player)
            {
                float h = NoExploreAbove.Value;
                return h <= 0f || player == null || player.transform.position.y <= h;
            }
        }

        // Marked places (traders, ...) that first come into range while you're high up (above NoMapExploreAbove)
        // stay off your map until you pass near them on the ground. Places seen any other way show as usual.
        // Kept per character and world, so it survives relogging. Only the local map is filtered.
        [HarmonyPatch(typeof(Minimap), "UpdateLocationPins")]
        private static class LocationPinsPatch
        {
            internal static bool Active;
            private static void Prefix() => Active = true;
            private static void Finalizer() => Active = false;
        }

        [HarmonyPatch(typeof(ZoneSystem), "GetLocationIcons")]
        private static class HideIconsSeenFromAbove
        {
            private const float NearOnGround = 300f;
            private static readonly HashSet<string> Known = new HashSet<string>();
            private static HashSet<string> _hidden;
            private static string _key;
            private static Player _player;
            private static float _since;

            private static string Id(Vector3 p) => $"{Mathf.RoundToInt(p.x)},{Mathf.RoundToInt(p.z)}";

            /// <summary>For testing: hide every marked place, as if all were first seen from above.</summary>
            internal static int HideAll()
            {
                var player = Player.m_localPlayer;
                if (player == null || _hidden == null || ZoneSystem.instance == null) return 0;
                var icons = new Dictionary<Vector3, string>();
                ZoneSystem.instance.GetLocationIcons(icons);
                foreach (var p in icons.Keys) { _hidden.Add(Id(p)); Known.Add(Id(p)); }
                player.m_customData[_key] = string.Join(";", _hidden);
                if (Minimap.instance != null) Traverse.Create(Minimap.instance).Field("m_updateLocationsTimer").SetValue(0f);
                return icons.Count;
            }

            private static void Postfix(Dictionary<Vector3, string> icons)
            {
                var player = Player.m_localPlayer;
                if (!LocationPinsPatch.Active || player == null || ZNet.instance == null) return;
                if (player != _player)                                   // new session or character: load its list
                {
                    _player = player;
                    _since = Time.time;
                    Known.Clear();
                    _key = "Yggdrasil.HiddenIcons." + ZNet.instance.GetWorldUID();
                    _hidden = new HashSet<string>();
                    if (player.m_customData.TryGetValue(_key, out var saved))
                        foreach (var id in saved.Split(new[] { ';' }, System.StringSplitOptions.RemoveEmptyEntries)) _hidden.Add(id);
                    foreach (var p in icons.Keys) Known.Add(Id(p));     // what's there on arrival counts as seen
                    foreach (var id in _hidden) Known.Add(id);
                }
                float limit = NoExploreAbove.Value;
                var pos = player.transform.position;
                // (the first moments after arriving don't count: the map's places are still coming in from the server)
                bool high = limit > 0f && pos.y > limit && Time.time - _since > 20f;
                bool changed = false;
                foreach (var p in icons.Keys)
                {
                    var id = Id(p);
                    if (Known.Add(id) && high) { _hidden.Add(id); changed = true; }
                    if (!high && _hidden.Contains(id) && new Vector2(p.x - pos.x, p.z - pos.z).magnitude < NearOnGround)
                    {
                        _hidden.Remove(id);                              // passed it on the ground
                        changed = true;
                    }
                }
                if (changed) player.m_customData[_key] = string.Join(";", _hidden);
                if (_hidden.Count == 0) return;
                foreach (var p in icons.Keys.ToList())
                    if (_hidden.Contains(Id(p))) icons.Remove(p);
            }
        }

        // No distance haze above the clouds (fades out over the first 300 m).
        [HarmonyPatch(typeof(EnvMan), "SetEnv")]
        private static class HighFogPatch
        {
            private static void Postfix()
            {
                float h = AboveClouds;
                var p = Player.m_localPlayer;
                if (h <= 0f || p == null) return;
                float k = Mathf.Clamp01((p.transform.position.y - h) / 300f);
                if (k > 0f) RenderSettings.fogDensity *= 1f - k;
            }
        }

        // Up in the tree it's cold, and higher up freezing, whatever the weather says.
        [HarmonyPatch(typeof(EnvMan), "CalculateCold")]
        private static class ColdPatch
        {
            private static void Postfix(ref bool __result)
            {
                var p = Player.m_localPlayer;
                if (p != null && p.transform.position.y > AboveClouds) __result = true;
            }
        }

        [HarmonyPatch(typeof(EnvMan), "CalculateFreezing")]
        private static class FreezingPatch
        {
            private static void Postfix(ref bool __result)
            {
                var p = Player.m_localPlayer;
                if (p != null && p.transform.position.y > FreezingAbove) __result = true;
            }
        }

        /// <summary>A position as the goto command takes it (x z), with the height.</summary>
        internal static string Where(Vector3 p) => $"x {p.x:F0} z {p.z:F0}, height {p.y:F0}";

        // The branch lives in a bundle-loaded part of the scene, so give it a few seconds to appear.
        /// <summary>The settings the tree's shape depends on (what must match between players).</summary>
        internal static string TreeSettings() =>
            $"{SolidTree.Value}|{FineThickness.Value}|{ShootsEnabled.Value}|{MaxShoots.Value}|{MinShootScale.Value}|{TipThickness.Value}|{GroundClearance.Value}|{TreeBarkOnShoots.Value}";

        internal static string BuiltWith = "";

        private static void RebuildIfChanged()
        {
            var tree = WorldTree.Current;
            if (tree == null || TreeSettings() == BuiltWith) return;
            Log.LogInfo("Server settings differ from the ones the tree was built with; rebuilding it");
            var branch = tree.Branch;
            tree.Destroy();
            if (branch != null) WorldTree.Build(branch, FineThickness.Value);
        }

        private IEnumerator BuildWhenReady()
        {
            for (int i = 0; i < 60; i++)
            {
                if (WorldTree.Current != null)
                    yield break;
                var branch = WorldTree.FindBranch();
                if (branch != null)
                {
                    WorldTree.Build(branch, FineThickness.Value);
                    yield break;
                }
                yield return new WaitForSeconds(0.5f);
            }
            Log.LogWarning("World tree not found; it stays non-solid. (Another mod may remove it, or a game update moved it.)");
        }

        internal static string GetPath(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent)
                parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private class TeleportCommand : ConsoleCommand
        {
            public override string Name => "ygg_tp";
            public override string Help => "[x z [height] | base | v x z] Like goto, but onto the world tree (base: the shore at the trunk; v: x z on the unmoved tree): lands on top of it at x z (default: the trunk), or at the given height (no limit)";
            public override bool IsCheat => true;

            public override void Run(string[] args)
            {
                float x = 6000f, z = 900f, y = float.NaN;
                var tree = WorldTree.Current;
                if (args.Length == 0) args = new[] { "v", "6000", "900" }; // the trunk, wherever the tree now stands
                // "ygg_tp base": the shore where the trunk meets the land.
                if (args.Length == 1 && args[0] == "base")
                {
                    if (tree?.Placed == null) { Console.instance.Print("Tree not placed (see the log)"); return; }
                    var at = tree.Placed.Shore;
                    // The contact point is under the trunk: walk west until the tree is no longer overhead.
                    for (int i = 0; i < 300 && tree.FindTop(at.x, at.z, out var over) && over.y > at.y - 2f; i++)
                        at.x -= 10f;
                    at.y = WorldGenerator.instance != null ? Mathf.Max(WorldGenerator.instance.GetHeight(at.x, at.z), ZoneSystem.instance.m_waterLevel) : at.y;
                    at += Vector3.up * 3f;
                    Console.instance.Print($"Teleporting to the foot of the trunk, {Where(at)}");
                    Player.m_localPlayer?.TeleportTo(at, Player.m_localPlayer.transform.rotation, distantTeleport: true);
                    return;
                }
                // "ygg_tp v x z": x z on the vanilla (unmoved) tree, followed to where the tree is now.
                if (args.Length == 3 && args[0] == "v" && float.TryParse(args[1], out var vx) && float.TryParse(args[2], out var vz))
                {
                    if (tree?.Placed == null) { Console.instance.Print("Tree not placed (see the log)"); return; }
                    var q = tree.Placed.FromVanilla.MultiplyPoint3x4(new Vector3(vx, 0f, vz));
                    args = new[] { q.x.ToString("F0"), q.z.ToString("F0") };
                }
                if (args.Length == 1 || (args.Length >= 2 && (!float.TryParse(args[0], out x) || !float.TryParse(args[1], out z)))
                    || (args.Length >= 3 && !float.TryParse(args[2], out y)))
                {
                    Console.instance.Print("Usage: ygg_tp [x z [height]]   (x z as for goto), ygg_tp base, or ygg_tp v x z (vanilla tree coordinates)");
                    return;
                }
                var player = Player.m_localPlayer;
                if (player == null)
                    return;
                Vector3 target;
                if (!float.IsNaN(y))
                    target = new Vector3(x, y, z);
                else if (WorldTree.Current != null && WorldTree.Current.FindTop(x, z, out var top))
                    target = top + Vector3.up * 1.5f;
                else
                {
                    Console.instance.Print($"No solid tree at x {x:F0} z {z:F0}. Give a height to go there anyway: ygg_tp {x:F0} {z:F0} 1000");
                    return;
                }
                Console.instance.Print($"Teleporting to {Where(target)}");
                player.TeleportTo(target, player.transform.rotation, distantTeleport: true);
            }
        }

        private class CleanCommand : ConsoleCommand
        {
            public override string Name => "ygg_clean";
            public override string Help => "Remove plants and rocks that were wrongly placed inside the tree (in the loaded area around you)";
            public override bool IsCheat => true;
            public override void Run(string[] args) => Console.instance.Print($"Removed {Vegetation.CleanInside()} objects from inside the tree");
        }

        private class ForestCommand : ConsoleCommand
        {
            public override string Name => "ygg_forest";
            public override string Help => "[radius m] Grow the branch-top trees in zones around you that were generated before this mod (default 300 m). Run once per area.";
            public override bool IsCheat => true;
            public override void Run(string[] args)
            {
                float r = 300f;
                if (args.Length >= 1) float.TryParse(args[0], out r);
                var p = Player.m_localPlayer;
                if (p == null || ZoneSystem.instance == null) return;
                int zones = 0, trees = 0;
                int n = Mathf.CeilToInt(r / ZoneSystem.c_ZoneSize);
                for (int dx = -n; dx <= n; dx++)
                    for (int dy = -n; dy <= n; dy++)
                    {
                        var z = ZoneSystem.GetZone(p.transform.position + new Vector3(dx, 0f, dy) * ZoneSystem.c_ZoneSize);
                        trees += Vegetation.Populate(z.x, z.y, ZoneSystem.GetZonePos(z), ZoneSystem.SpawnMode.Full, null);
                        zones++;
                    }
                Console.instance.Print($"Grew {trees} trees in {zones} zones");
            }
        }

        private class PowerCommand : ConsoleCommand
        {
            public override string Name => "ygg_power";
            public override string Help => "Reset your Forsaken power cooldown; 'ygg_power give' also gives you Hræsvelgr's power";
            public override bool IsCheat => true;
            public override void Run(string[] args)
            {
                var p = Player.m_localPlayer;
                if (p == null) return;
                if (args.Length >= 1 && args[0] == "give") p.SetGuardianPower(Eagle.PowerName);
                p.m_guardianPowerCooldown = 0f;
                Console.instance.Print("Forsaken power cooldown reset");
            }
        }

        private class MapResetCommand : ConsoleCommand
        {
            public override string Name => "ygg_mapreset";
            public override string Help => "For testing: reset map exploration (like resetmap) and hide every marked place (traders etc.) until you pass it on the ground";
            public override bool IsCheat => true;
            public override void Run(string[] args)
            {
                Minimap.instance?.Reset();
                int n = HideIconsSeenFromAbove.HideAll();
                Console.instance.Print($"Map reset; {n} marked places hidden");
            }
        }

        private class EagleCommand : ConsoleCommand
        {
            public override string Name => "ygg_eagle";
            public override string Help => "Go to Hræsvelgr's nest; 'ygg_eagle spawn' calls the eagle without an offering";
            public override bool IsCheat => true;
            public override void Run(string[] args)
            {
                if (!Eagle.HasNest) { Console.instance.Print("No nest on this tree"); return; }
                if (args.Length >= 1 && args[0] == "spawn") { Eagle.SpawnBoss(); return; }
                Player.m_localPlayer?.TeleportTo(Eagle.Nest + new Vector3(9f, 2f, 9f), Player.m_localPlayer.transform.rotation, true);
                Console.instance.Print($"Nest at {Where(Eagle.Nest)}");
            }
        }

        private class TowersCommand : ConsoleCommand
        {
            public override string Name => "ygg_towers";
            public override string Help => "List the Dvergr tower sites; 'spawn' adds towers in areas generated before this mod (run once); 'clear' removes the towers (and their rocks) in loaded areas";
            public override bool IsCheat => true;
            public override void Run(string[] args)
            {
                foreach (var s in Towers.Sites) Console.instance.Print($"Tower site: ygg_tp {s.x:F0} {s.z:F0}  (height {s.y:F0})");
                if (Towers.UsableSummary != "") Console.instance.Print(Towers.UsableSummary);
                if (args.Length >= 1 && args[0] == "clear")
                    Console.instance.Print($"Removed {Towers.ClearSpawned()} objects at the tower sites");
                if (args.Length >= 1 && args[0] == "spawn")
                {
                    int n = 0;
                    foreach (var s in Towers.Sites.ToList())
                    {
                        var z = ZoneSystem.GetZone(s);
                        if (Traverse.Create(ZoneSystem.instance).Method("IsZoneGenerated", new[] { typeof(Vector2s) }).GetValue<bool>(z)) n += Towers.SpawnInZone(z.x, z.y, ZoneSystem.SpawnMode.Full, null);
                    }
                    Console.instance.Print($"Spawned {n} towers in already-generated zones");
                }
            }
        }

        private class CullCommand : ConsoleCommand
        {
            public override string Name => "ygg_cull";
            public override string Help => "<0|1|2> Bark face culling, live: 0 both sides, 1 front faces hidden, 2 back faces hidden (vanilla)";

            public override void Run(string[] args)
            {
                if (WorldTree.Current == null) { Console.instance.Print("Solid tree not built"); return; }
                if (args.Length < 1 || !int.TryParse(args[0], out var c) || c < 0 || c > 2)
                {
                    Console.instance.Print("Usage: ygg_cull <0|1|2>");
                    return;
                }
                var msg = WorldTree.Current.ApplyCull(c);
                Console.instance.Print(msg);
                Log.LogInfo("[cull] " + msg);
            }
        }

        private class FineCommand : ConsoleCommand
        {
            public override string Name => "ygg_fine";
            public override string Help => "[metres] Rebuild the tree with a new thin-shoot thickness (for tuning; local only, not saved)";
            public override bool IsCheat => true;

            public override void Run(string[] args)
            {
                if (args.Length < 1 || !float.TryParse(args[0], out var t))
                {
                    Console.instance.Print($"Usage: ygg_fine <metres>   (now {WorldTree.Current?.Thickness ?? FineThickness.Value:F0})");
                    return;
                }
                var branch = WorldTree.Current != null ? WorldTree.Current.Branch : WorldTree.FindBranch();
                if (branch == null)
                {
                    Console.instance.Print("World tree not found");
                    return;
                }
                WorldTree.Current?.Destroy();
                WorldTree.Build(branch, t);
                Console.instance.Print(WorldTree.Current?.Summary ?? "Build failed, see log");
            }
        }

        private class InfoCommand : ConsoleCommand
        {
            public override string Name => "ygg_info";
            public override string Help => "Print world tree and camera details (for development)";

            public override void Run(string[] args)
            {
                void Out(string s) { Console.instance.Print(s); Log.LogInfo("[info] " + s); }

                var tree = WorldTree.Current;
                var branch = tree != null ? tree.Branch : WorldTree.FindBranch();
                if (branch == null)
                    Out("World tree: not found");
                else
                {
                    var t = branch.transform;
                    Out($"World tree: {GetPath(t)} pos {t.position:F0} scale {t.lossyScale.x:F0} layer {LayerMask.LayerToName(t.gameObject.layer)} active {t.gameObject.activeInHierarchy}");
                }
                Out(tree != null ? tree.Summary : "Solid tree: not built");
                if (tree != null && GameCamera.instance != null)
                    foreach (var line in tree.Diagnose(GameCamera.instance.transform.position))
                        Out(line);
                Out($"Shoot draw distance: {ShootDrawDistance:F0} m (LOD bias {QualitySettings.lodBias}, normal shoot size {ShootGrower.NormalSize:F1}, cull height {ShootGrower.NormalCullHeight:F3})");
                Out($"Overworld render group active: {RenderGroupSystem.IsGroupActive(RenderGroup.Overworld)}");

                var gc = GameCamera.instance;
                if (gc != null)
                {
                    var main = gc.GetComponent<Camera>();
                    if (main != null)
                        Out($"Main camera: far {main.farClipPlane:F0} at {Where(main.transform.position)}");
                }
                var p = Player.m_localPlayer;
                if (p != null)
                {
                    var pos = p.transform.position;
                    Out($"Player: {Where(pos)}, in interior {p.InInterior()}, on ground {p.IsOnGround()}, weather {EnvMan.instance?.GetCurrentEnvironment()?.m_name}");
                    if (tree != null && tree.FindTop(pos.x, pos.z, out var top))
                        Out($"  tree top here: {top.y:F0}");
                }
            }
        }
    }
}
