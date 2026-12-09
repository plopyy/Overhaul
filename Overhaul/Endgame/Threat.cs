using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Overhaul.Leveling;
using UnityEngine;

namespace Overhaul.Endgame
{
    // Threat (like Diablo 4's Infernal Hordes): kills in the biome the player stands in fill a gauge (Normal 1, Captain 2,
    // Elite 5; bosses, Meadows, Ocean and dungeons never count). Changing biome empties it. Full gauge (Black Forest 20, +20
    // per biome, at most 100) starts the event on that player's client (ThreatEvent): waves, then a final champion or boss.
    // The server owns the gauges (kills come from the XP reward, already checked there); the client tells it how the event
    // ended, then kills don't count for 30 s.
    internal static class Threat
    {
        internal const string GaugeRpc = "Overhaul_ThreatGauge", StartRpc = "Overhaul_ThreatStart", EndRpc = "Overhaul_ThreatEnd";
        internal const float Cooldown = 30f, DungeonHeight = 3000f;
        internal static readonly string[] Biomes = { "BlackForest", "Swamp", "Mountain", "Plains", "Mistlands", "AshLands", "DeepNorth" };

        sealed class Gauge { public string Biome; public int Points; public bool Event; public float CooldownUntil; }
        static readonly Dictionary<long, Gauge> gauges = new Dictionary<long, Gauge>();
        static float nextBiomeCheck;

        // Client side: the gauge shown in the HUD.
        internal static int Points, Max;
        internal static event Action Changed;

        internal static string BiomeName(Heightmap.Biome biome)
        {
            switch (biome)
            {
                case Heightmap.Biome.BlackForest: return "BlackForest";
                case Heightmap.Biome.Swamp: return "Swamp";
                case Heightmap.Biome.Mountain: return "Mountain";
                case Heightmap.Biome.Plains: return "Plains";
                case Heightmap.Biome.Mistlands: return "Mistlands";
                case Heightmap.Biome.AshLands: return "AshLands";
                case Heightmap.Biome.DeepNorth: return "DeepNorth";
                default: return null;
            }
        }
        // 1 for the Black Forest up to 7 for the Deep North; 0 where there is no threat.
        internal static int Tier(string biome) => Array.IndexOf(Biomes, biome) + 1;
        internal static int GaugeMax(string biome) => Math.Min(100, 20 * Tier(biome));
        internal static int Waves(string biome) => Math.Min(5, Tier(biome));
        static int PointsOf(string category) => category == "Normal" ? 1 : category == "Captain" ? 2 : category == "Elite" ? 5 : 0;

        // Where a player stands: null in Meadows, Ocean, dungeons and unknown places.
        internal static string BiomeAt(Vector3 position)
        {
            if (position.y > DungeonHeight || WorldGenerator.instance == null) return null;
            return BiomeName(WorldGenerator.instance.GetBiome(position));
        }

        // Server: a kill rewarded to these players (peer IDs, ZNet.GetUID() for the host's own player).
        internal static void OnKill(string prefab, IEnumerable<KeyValuePair<long, Vector3>> players)
        {
            if (!LevelingConfig.Current.Monsters.TryGetValue(prefab, out var rule)) return;
            int points = PointsOf(rule.Category); if (points <= 0) return;
            foreach (var p in players)
            {
                string biome = BiomeAt(p.Value); if (biome == null) continue;
                var gauge = Get(p.Key);
                if (gauge.Biome != biome) { gauge.Biome = biome; gauge.Points = 0; }
                if (gauge.Event || Time.time < gauge.CooldownUntil) continue;
                gauge.Points = Math.Min(GaugeMax(biome), gauge.Points + points);
                if (gauge.Points >= GaugeMax(biome)) { gauge.Event = true; Send(p.Key, StartRpc, biome); }
                SendGauge(p.Key, gauge);
            }
        }

        static Gauge Get(long id) { if (!gauges.TryGetValue(id, out var g)) gauges[id] = g = new Gauge(); return g; }

        static void SendGauge(long id, Gauge gauge) => Send(id, GaugeRpc, gauge.Points + "|" + (gauge.Biome != null ? GaugeMax(gauge.Biome) : 0));

        static void Send(long id, string rpc, string value)
        {
            if (id == ZNet.GetUID()) { if (rpc == GaugeRpc) OnGauge(0, value); else OnStart(0, value); }
            else ZRoutedRpc.instance.InvokeRoutedRPC(id, rpc, value);
        }

        // Server, every second: a player out of the gauge's biome empties it (not during an event).
        static void CheckBiomes()
        {
            if (!ZNet.instance || !ZNet.instance.IsServer() || Time.time < nextBiomeCheck) return;
            nextBiomeCheck = Time.time + 1f;
            foreach (var entry in gauges.ToList())
            {
                Vector3? position = null;
                if (entry.Key == ZNet.GetUID()) { if (Player.m_localPlayer) position = Player.m_localPlayer.transform.position; }
                else
                {
                    var peer = ZNet.instance.GetPeer(entry.Key);
                    if (peer == null) { gauges.Remove(entry.Key); continue; }
                    var zdo = ZDOMan.instance.GetZDO(peer.m_characterID); if (zdo != null) position = zdo.GetPosition();
                }
                var gauge = entry.Value;
                if (position == null || gauge.Event || gauge.Points == 0) continue;
                if (BiomeAt(position.Value) != gauge.Biome) { gauge.Points = 0; SendGauge(entry.Key, gauge); }
            }
        }

        // Server: the event of that player is over (cleared, failed or cancelled): gauge empty, 30 s before kills count again.
        static void OnEnd(long sender, bool cleared)
        {
            if (!ZNet.instance.IsServer() || !gauges.TryGetValue(sender, out var gauge) || !gauge.Event) return;
            gauge.Event = false; gauge.Points = 0; gauge.CooldownUntil = Time.time + Cooldown;
            Utility.Log.LogInfo("Threat event of " + sender + (cleared ? " cleared" : " ended"));
            SendGauge(sender, gauge);
        }

        internal static void ReportEnd(bool cleared)
        {
            if (ZNet.instance.IsServer()) OnEnd(ZNet.GetUID(), cleared);
            else ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.instance.GetServerPeerID(), EndRpc, cleared);
        }

        static void OnGauge(long sender, string value)
        {
            var parts = value.Split('|');
            if (parts.Length != 2 || !int.TryParse(parts[0], out int points) || !int.TryParse(parts[1], out int max)) return;
            Points = points; Max = max; Changed?.Invoke();
        }

        static void OnStart(long sender, string biome) { if (Player.m_localPlayer && Tier(biome) > 0) ThreatEvent.Begin(Player.m_localPlayer, biome); }

        [HarmonyPatch(typeof(Game), "Start")]
        private static class Register
        {
            private static void Postfix()
            {
                gauges.Clear(); Points = Max = 0;
                ZRoutedRpc.instance.Register<string>(GaugeRpc, OnGauge);
                ZRoutedRpc.instance.Register<string>(StartRpc, OnStart);
                ZRoutedRpc.instance.Register<bool>(EndRpc, OnEnd);
            }
        }

        [HarmonyPatch(typeof(ZNet), "Update")]
        private static class Tick { private static void Postfix() => CheckBiomes(); }
    }
}
