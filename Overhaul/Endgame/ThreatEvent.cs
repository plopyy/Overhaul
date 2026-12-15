using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Overhaul.Leveling;
using UnityEngine;

namespace Overhaul.Endgame
{
    // The threat event, run by the client of the player whose gauge filled (Threat): a big rumble, then the biome's waves
    // (Black Forest 1, +1 per biome, at most 5), each 0-1 elite, 2-3 captains and 3-5 normals of that biome around the
    // event's centre (normals and captains 6-16 m away, elites and the final foe 16-20 m), all hunting that player. The next wave comes after 1 min or as soon as the previous one is
    // cleared; a wave still alive when the following one's minute ends stops the event (2 waves alive at most). After the
    // last wave: the final foe (a champion up to the Plains, an upgraded Elder in the Mistlands, an upgraded Moder in the Deep
    // North). Killing it ends the event. The event area is the 20 m circle where it started; it stops after 15 s with no
    // player within 30 m of its centre (a little margin to fight outside the bubble). On a stop the event's creatures vanish.
    internal sealed class ThreatEvent : MonoBehaviour
    {
        internal const string TagKey = "Overhaul.Threat";
        internal const float Radius = 20f;
        const float CancelRange = 30f, AreaGrace = 15f, WaveTime = 60f, InnerMin = 6f, InnerMax = 16f;
        static readonly string[] Excluded = { "Hildir", "_nochest", "Bros", "Dverger", "Dyrnwyn", "Serpent", "Leech", "Hare", "Moose", "Deer", "Seal" };

        internal static ThreatEvent Current;
        Player player; string biome; Vector3 center; int total, spawned; long id;
        readonly List<List<ZDOID>> waves = new List<List<ZDOID>>();
        float lastSpawn, emptySince = -1f, nextCheck; ZDOID final = ZDOID.None; bool finalSpawned, over;

        internal static void Begin(Player player, string biome)
        {
            if (Current) return;
            var go = new GameObject("OverhaulThreatEvent");
            Current = go.AddComponent<ThreatEvent>();
            Current.player = player; Current.biome = biome; Current.center = player.transform.position;
            Current.total = Threat.Waves(biome); Current.id = player.GetPlayerID();
            Magic.Warnings.Play(Magic.Warnings.Thunder, player.transform.position);
            Current.Banner(Localization.instance.Localize("$overhaul_threat_start"));
            Utility.Log.LogInfo("Threat event started in " + biome + " (" + Current.total + " waves)");
            Current.SpawnWave();
        }

        void Update()
        {
            if (over || Time.time < nextCheck) return;
            nextCheck = Time.time + .5f;
            if (!player || player.IsDead() && !AnyoneInArea()) { Stop(false); return; }
            // Event area: no player within 30 m of the centre for 15 s cancels it.
            if (AnyoneInArea()) emptySince = -1f;
            else if (emptySince < 0f) emptySince = Time.time;
            else if (Time.time - emptySince > AreaGrace) { Stop(false); return; }

            if (finalSpawned) { if (!Alive(final)) Stop(true); return; }
            bool lastCleared = waves.Count == 0 || !waves[waves.Count - 1].Any(Alive);
            bool timedOut = Time.time - lastSpawn >= WaveTime;
            if (timedOut && !lastCleared && waves.Count >= 2 && waves[waves.Count - 2].Any(Alive)) { Stop(false); return; }
            if (spawned < total) { if (lastCleared || timedOut) SpawnWave(); return; }
            if (waves.All(w => !w.Any(Alive))) SpawnFinal();
        }

        bool AnyoneInArea()
        {
            foreach (var p in Player.GetAllPlayers())
            {
                if (!p || p.IsDead()) continue;
                var d = p.transform.position - center; d.y = 0;
                if (d.magnitude <= CancelRange) return true;
            }
            return false;
        }

        static bool Alive(ZDOID zdo)
        {
            if (zdo.IsNone() || ZDOMan.instance.GetZDO(zdo) == null) return false;
            var obj = ZNetScene.instance.FindInstance(zdo);
            var character = obj ? obj.GetComponent<Character>() : null;
            return !character || !character.IsDead();
        }

        // Creatures of the event's biome by rank, the ones a wave can use.
        List<GameObject> Pool(string category) => LevelingConfig.Current.Monsters
            .Where(m => m.Value.Biome == biome && m.Value.Category == category && !Excluded.Any(x => m.Key.Contains(x)))
            .Select(m => ZNetScene.instance.GetPrefab(m.Key))
            .Where(p => p && p.GetComponent<MonsterAI>() && !p.GetComponent<MonsterAI>().m_avoidLand)
            .ToList();

        void SpawnWave()
        {
            var wave = new List<ZDOID>();
            foreach (var (category, min, max) in new[] { ("Elite", 0, 1), ("Captain", 2, 3), ("Normal", 3, 5) })
            {
                var pool = Pool(category); if (pool.Count == 0) continue;
                int count = Random.Range(min, max + 1);
                for (int i = 0; i < count; i++) { var c = Spawn(pool[Random.Range(0, pool.Count)], 1, category == "Elite"); if (c) wave.Add(c.GetZDOID()); }
            }
            waves.Add(wave); spawned++; lastSpawn = Time.time;
            Banner(Localization.instance.Localize("$overhaul_threat_wave", spawned.ToString(), total.ToString()));
        }

        // Big banner, the same as a new biome or a level up; another player than the local one gets the usual centre message.
        void Banner(string text)
        {
            if (!player) return;
            if (player == Player.m_localPlayer && MessageHud.instance) MessageHud.instance.ShowBiomeFoundMsg(text, true);
            else player.Message(MessageHud.MessageType.Center, text);
        }

        void SpawnFinal()
        {
            int tier = Threat.Tier(biome);
            // Mistlands and Deep North: upgraded bosses. Up to the Plains (and the Ashlands, still to decide): a biome elite as
            // a stand-in for the champion (aura elites are not made yet), at 2 stars.
            GameObject prefab = tier == 5 ? ZNetScene.instance.GetPrefab("gd_king") : tier == 7 ? ZNetScene.instance.GetPrefab("Dragon") : null;
            if (!prefab) { var pool = Pool("Elite"); if (pool.Count > 0) prefab = pool[Random.Range(0, pool.Count)]; }
            var foe = prefab ? Spawn(prefab, 3, true) : null;
            finalSpawned = true; final = foe ? foe.GetZDOID() : ZDOID.None;
            Banner(Localization.instance.Localize("$overhaul_threat_final"));
        }

        // Normals and captains 6-16 m from the event's centre, elites and the final foe on its edge (16-20 m).
        Character Spawn(GameObject prefab, int level, bool outer)
        {
            Vector3 at = center;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                var dir = Random.insideUnitCircle.normalized * (outer ? Random.Range(InnerMax, Radius) : Random.Range(InnerMin, InnerMax));
                var p = center + new Vector3(dir.x, 0, dir.y);
                if (!ZoneSystem.instance.GetSolidHeight(p, out float height)) continue;
                if (height < ZoneSystem.instance.m_waterLevel + .5f) continue;
                p.y = height + .5f; at = p; break;
            }
            var go = Instantiate(prefab, at, Quaternion.Euler(0, Random.Range(0, 360f), 0));
            var character = go.GetComponent<Character>(); if (!character) return null;
            if (level > 1) character.SetLevel(level);
            var view = go.GetComponent<ZNetView>();
            if (view && view.GetZDO() != null) view.GetZDO().Set(TagKey, id);
            var ai = go.GetComponent<MonsterAI>();
            if (ai) { ai.SetHuntPlayer(true); ai.m_targetCreature = player; ai.SetAlerted(true); }
            go.AddComponent<ThreatMob>();
            return character;
        }

        void Stop(bool cleared)
        {
            if (over) return;
            over = true;
            if (!cleared) Despawn(id);
            Banner(Localization.instance.Localize(cleared ? "$overhaul_threat_cleared" : "$overhaul_threat_failed"));
            Threat.ReportEnd(cleared);
            Destroy(gameObject);
        }

        void OnDestroy() { if (Current == this) Current = null; }

        // The loaded creatures of that player's event vanish (claiming them when another client simulates them).
        internal static void Despawn(long owner)
        {
            foreach (var mob in FindObjectsOfType<ThreatMob>()) if (mob.Owner == owner) mob.Vanish();
        }
    }

    // On every creature of a threat event: it vanishes once its event is over, or (on other clients, and after a reload)
    // when the event's player has been away for 30 s.
    internal sealed class ThreatMob : MonoBehaviour
    {
        ZNetView view; float awaySince = -1f, next;
        internal long Owner => view && view.GetZDO() != null ? view.GetZDO().GetLong(ThreatEvent.TagKey) : 0;

        void Awake() { view = GetComponent<ZNetView>(); next = Time.time + 5f; }

        void Update()
        {
            if (Time.time < next || !view || !view.IsValid() || !view.IsOwner()) return;
            next = Time.time + 2f;
            long owner = Owner;
            if (Player.m_localPlayer && Player.m_localPlayer.GetPlayerID() == owner) { if (!ThreatEvent.Current) Vanish(); return; }
            bool near = Player.GetAllPlayers().Any(p => p && p.GetPlayerID() == owner && Vector3.Distance(p.transform.position, transform.position) < 150f);
            if (near) awaySince = -1f;
            else if (awaySince < 0f) awaySince = Time.time;
            else if (Time.time - awaySince > 30f) Vanish();
        }

        internal void Vanish()
        {
            if (!view || !view.IsValid()) return;
            if (!view.IsOwner()) view.ClaimOwnership();
            ZNetScene.instance.Destroy(gameObject);
        }

        // Event creatures loaded again (zone reload) get their watcher back.
        [HarmonyPatch(typeof(Character), "Awake")]
        private static class Tag
        {
            private static void Postfix(Character __instance)
            {
                var zdo = __instance.m_nview ? __instance.m_nview.GetZDO() : null;
                if (zdo != null && zdo.GetLong(ThreatEvent.TagKey) != 0 && !__instance.GetComponent<ThreatMob>()) __instance.gameObject.AddComponent<ThreatMob>();
            }
        }
    }
}
