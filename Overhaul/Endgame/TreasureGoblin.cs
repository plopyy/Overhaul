using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Jotunn.Entities;
using Jotunn.Managers;
using Overhaul.Utility;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Overhaul.Endgame
{
    // Treasure goblin: a goblin carrying a sack of loot, idle where it spawned, running away when a player comes near and
    // vanishing with a laugh 30 s after it first fled (each hit taken restarts the 30 s). It never attacks.
    // Overhaul_TreasureGoblin replaces 0.5 % of natural mob spawns (no raids, no flyers or swimmers); Overhaul_TreasureGoblinMythic
    // is 1.5 times bigger with 1.5 times the health (world level 2 rule, spawned only by o_goblin mythic until world levels exist).
    // Both are the game's Goblin (components, animator controller, sounds) wearing the model of overhaul_treasuregoblin
    // (OverhaulLab TreasureGoblinBundle): its Visual children are swapped for TreasureGoblin_Visual and its humanoid avatar,
    // every reference to the old bones moved to the matching bones of the new model, and the aura of the version turned on.
    // Loot on death: about 300 coins in many small stacks of 5-10 and a few valuables of the biome.
    internal static class TreasureGoblin
    {
        internal const string Normal = "Overhaul_TreasureGoblin", Mythic = "Overhaul_TreasureGoblinMythic";
        // Off while the look is being tested: the goblins stay idle (the vanish timer only starts once they flee).
        internal const bool Flees = false;
        internal const float SpawnChance = .005f, VanishDelay = 30f, FleeDistance = 20f, RunSpeed = 8.5f;
        const string GoneKey = "overhaul_tg_gone", VanishRpc = "Overhaul_TreasureGoblinVanish";
        static AssetBundle bundle;
        internal static AudioClip[] Laughs = new AudioClip[0];
        internal static AudioClip HitLaugh;

        internal static void Initialize() => PrefabManager.OnVanillaPrefabsAvailable += Register;
        internal static void Shutdown() => PrefabManager.OnVanillaPrefabsAvailable -= Register;

        static void Register()
        {
            PrefabManager.OnVanillaPrefabsAvailable -= Register;
            if (PrefabManager.Instance.GetPrefab(Normal)) return;
            if (!bundle) bundle = EmbeddedAssets.LoadBundle("Overhaul.Assets.overhaul_treasuregoblin");
            var visual = bundle ? bundle.LoadAsset<GameObject>("TreasureGoblin_Visual") : null;
            var avatar = bundle ? bundle.LoadAsset<Avatar>("TreasureGoblin_Avatar") : null;
            if (!visual || !avatar) { Log.LogError("Treasure goblin: TreasureGoblin_Visual or its avatar missing from overhaul_treasuregoblin"); return; }
            HitLaugh = bundle.LoadAsset<AudioClip>("laugh02_75");
            Laughs = new[] { bundle.LoadAsset<AudioClip>("laugh03_75"), bundle.LoadAsset<AudioClip>("laugh04_75") }.Where(c => c).ToArray();
            Make(Normal, false, visual, avatar);
            Make(Mythic, true, visual, avatar);
        }

        static void Make(string name, bool mythic, GameObject look, Avatar avatar)
        {
            var prefab = PrefabManager.Instance.CreateClonedPrefab(name, "Goblin");
            if (!prefab) { Log.LogError("Treasure goblin: Goblin missing"); return; }
            var humanoid = prefab.GetComponent<Humanoid>();
            humanoid.m_name = mythic ? "$overhaul_treasuregoblin_mythic" : "$overhaul_treasuregoblin";
            humanoid.m_health = mythic ? 90 : 60;
            humanoid.m_runSpeed = RunSpeed; humanoid.m_speed = RunSpeed * .5f;
            humanoid.m_defaultItems = new GameObject[0]; humanoid.m_randomWeapon = new GameObject[0]; humanoid.m_randomArmor = new GameObject[0];
            humanoid.m_randomShield = new GameObject[0]; humanoid.m_randomSets = new Humanoid.ItemSet[0];
            humanoid.m_boss = false;
            // Death: no ragdoll, a puff.
            humanoid.m_deathEffects = Puff(humanoid.m_deathEffects);
            foreach (var t in new Type[] { typeof(CharacterDrop), typeof(Tameable), typeof(Procreation) })
            { var c = prefab.GetComponent(t); if (c) Object.DestroyImmediate(c); }
            var ai = prefab.GetComponent<MonsterAI>();
            if (ai) { ai.m_despawnInDay = false; ai.m_eventCreature = false; ai.m_enableHuntPlayer = false; ai.m_attackPlayerObjects = false;
                  // Only its own laughs: the goblin's idle laughs (played higher, random pitch), alert and wake-up sounds removed.
                  ai.m_idleSound = new EffectList(); ai.m_alertedEffects = new EffectList(); ai.m_wakeupEffects = new EffectList(); ai.m_sleepEffects = new EffectList(); }
            if (mythic) prefab.transform.localScale = Vector3.one * 1.5f;
            Dress(prefab, look, avatar, mythic);
            prefab.AddComponent<Brain>();
            PrefabManager.Instance.AddPrefab(new CustomPrefab(prefab, false));
        }

        static EffectList Puff(EffectList source)
        {
            var list = (source?.m_effectPrefabs ?? new EffectList.EffectData[0]).Where(e => e.m_prefab && !e.m_prefab.GetComponent<Ragdoll>()).ToList();
            var puff = PrefabManager.Instance.GetPrefab("vfx_odin_despawn") ?? PrefabManager.Instance.GetPrefab("vfx_ghost_death");
            if (puff) list.Add(new EffectList.EffectData { m_prefab = puff, m_enabled = true });
            return new EffectList { m_effectPrefabs = list.ToArray() };
        }

        // Swaps the goblin's model for the treasure goblin's and moves every reference to the old bones onto the new ones.
        static void Dress(GameObject prefab, GameObject look, Avatar avatar, bool mythic)
        {
            var animator = prefab.GetComponentInChildren<Animator>(true);
            var visual = animator.transform;
            var oldAvatar = animator.avatar;
            var oldSkin = visual.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var shader = oldSkin && oldSkin.sharedMaterial ? oldSkin.sharedMaterial.shader : null;
            var oldChildren = visual.Cast<Transform>().ToList();
            var copy = Object.Instantiate(look);
            // The model's root transform (unit scale and axis of the FBX) is kept by moving its children in world space.
            copy.transform.SetParent(visual, false);
            foreach (var child in copy.transform.Cast<Transform>().ToList()) child.SetParent(visual, true);
            Object.DestroyImmediate(copy);
            animator.avatar = avatar;
            // Old bone -> human bone -> new bone; anything else of the old model -> the visual root.
            var human = avatar.humanDescription.human.ToDictionary(h => h.humanName, h => h.boneName);
            var newBones = visual.GetComponentsInChildren<Transform>(true).Where(t => !oldChildren.Any(o => t.IsChildOf(o))).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
            var map = new Dictionary<Transform, Transform>();
            if (oldAvatar)
                foreach (var h in oldAvatar.humanDescription.human)
                {
                    var old = oldChildren.SelectMany(o => o.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == h.boneName);
                    if (old && human.TryGetValue(h.humanName, out var bone) && newBones.TryGetValue(bone, out var target)) map[old] = target;
                }
            var newBody = visual.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(s => s.name != "Goblet" && !oldChildren.Any(o => s.transform.IsChildOf(o)));
            Transform Map(Transform t)
            {
                if (!t || !oldChildren.Any(o => t == o || t.IsChildOf(o))) return t;
                if (map.TryGetValue(t, out var m)) return m;
                for (var p = t.parent; p && p != visual; p = p.parent) if (map.TryGetValue(p, out var up)) return up;
                return visual;
            }
            foreach (var component in prefab.GetComponentsInChildren<MonoBehaviour>(true))
                foreach (var field in AccessTools.GetDeclaredFields(component.GetType()).Concat(component.GetType().BaseType != null ? AccessTools.GetDeclaredFields(component.GetType().BaseType) : new List<System.Reflection.FieldInfo>()))
                {
                    if (field.IsStatic) continue;
                    if (field.FieldType == typeof(Transform)) field.SetValue(component, Map((Transform)field.GetValue(component)));
                    else if (field.FieldType == typeof(Transform[]) && field.GetValue(component) is Transform[] array) field.SetValue(component, array.Select(Map).ToArray());
                    else if (field.FieldType == typeof(SkinnedMeshRenderer) && field.GetValue(component) is SkinnedMeshRenderer smr && oldChildren.Any(o => smr.transform.IsChildOf(o))) field.SetValue(component, newBody);
                    else if (field.FieldType == typeof(CharacterAnimEvent.Foot[]) && field.GetValue(component) is CharacterAnimEvent.Foot[] feet) foreach (var f in feet) f.m_transform = Map(f.m_transform);
                }
            var vis = prefab.GetComponent<VisEquipment>();
            if (vis) { vis.m_models = new VisEquipment.PlayerModel[0]; vis.m_bodyModel = newBody; }
            foreach (var level in prefab.GetComponentsInChildren<LevelEffects>(true)) Object.DestroyImmediate(level);
            foreach (var o in oldChildren) Object.DestroyImmediate(o.gameObject);
            // The game's creature shader on the stand-in materials (it cannot ship in a bundle), keeping their textures.
            if (shader)
                foreach (var r in visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    r.sharedMaterials = r.sharedMaterials.Select(m => { if (!m) return m; var n = new Material(m) { shader = shader }; n.SetTexture("_MainTex", m.mainTexture); return n; }).ToArray();
            var aura = visual.Find(mythic ? "AuraMythic" : "Aura"); if (aura) aura.gameObject.SetActive(true);
        }

        internal static bool Is(Character c) => c && c.GetComponent<Brain>();
        internal static GameObject Spawn(Vector3 position, bool mythic)
        {
            var prefab = ZNetScene.instance ? ZNetScene.instance.GetPrefab(mythic ? Mythic : Normal) : null;
            return prefab ? Object.Instantiate(prefab, position, Quaternion.Euler(0, UnityEngine.Random.Range(0, 360f), 0)) : null;
        }

        // Behaviour on every machine: presence laughs (all), the escape and the vanish timer (owner).
        internal sealed class Brain : MonoBehaviour
        {
            Character character; ZNetView view; AudioSource audio; float nextLaugh, nextCheck; bool vanishing;
            void Awake()
            {
                character = GetComponent<Character>(); view = GetComponent<ZNetView>();
                nextLaugh = Time.time + UnityEngine.Random.Range(3f, 10f);
                if (view && view.IsValid()) view.Register(VanishRpc, sender => OnVanish());
            }
            AudioSource Audio()
            {
                if (audio) return audio;
                audio = gameObject.AddComponent<AudioSource>(); audio.spatialBlend = 1; audio.minDistance = 6; audio.maxDistance = 60;
                audio.rolloffMode = AudioRolloffMode.Linear; audio.dopplerLevel = 0;
                var native = ZNetScene.instance ? ZNetScene.instance.GetPrefab("sfx_goblin_idle") : null;
                var source = native ? native.GetComponentInChildren<AudioSource>(true) : null;
                if (source) audio.outputAudioMixerGroup = source.outputAudioMixerGroup;
                else if (AudioMan.instance) audio.outputAudioMixerGroup = AudioMan.instance.m_masterMixer.FindMatchingGroups("SFX").FirstOrDefault();
                return audio;
            }
            internal void Laugh(AudioClip clip) { if (clip && !(ZNet.instance && ZNet.instance.IsDedicated())) Audio().PlayOneShot(clip); }
            void Update()
            {
                if (vanishing || !character || character.IsDead()) return;
                if (Time.time >= nextLaugh && Laughs.Length > 0) { nextLaugh = Time.time + UnityEngine.Random.Range(15f, 30f); Laugh(Laughs[UnityEngine.Random.Range(0, Laughs.Length)]); }
                if (!view || !view.IsValid() || !view.IsOwner() || Time.time < nextCheck) return;
                nextCheck = Time.time + .25f;
                float gone = view.GetZDO().GetFloat(GoneKey, 0);
                if (gone > 0 && ZNet.instance.GetTimeSeconds() >= gone) { vanishing = true; view.InvokeRPC(ZNetView.Everybody, VanishRpc); Invoke(nameof(Remove), .3f); }
            }
            void OnVanish()
            {
                vanishing = true;
                var puff = ZNetScene.instance ? ZNetScene.instance.GetPrefab("vfx_odin_despawn") : null;
                if (puff) Instantiate(puff, transform.position, Quaternion.identity);
                if (Laughs.Length > 0 && !(ZNet.instance && ZNet.instance.IsDedicated()))
                {
                    var go = new GameObject("Overhaul goblin laugh"); go.transform.position = transform.position;
                    var a = go.AddComponent<AudioSource>(); a.clip = Laughs[0]; a.spatialBlend = 1; a.maxDistance = 60; a.rolloffMode = AudioRolloffMode.Linear;
                    a.outputAudioMixerGroup = Audio().outputAudioMixerGroup; a.Play(); Destroy(go, 4);
                }
                foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            }
            void Remove() { if (view && view.IsValid() && view.IsOwner()) ZNetScene.instance.Destroy(gameObject); }
            // Owner: idle until a player comes near, then flee for good; the 30 s start at the first flight.
            internal void Think(MonsterAI ai, float dt)
            {
                if (vanishing) { ai.StopMoving(); return; }
                var zdo = view.GetZDO();
                var player = Player.GetClosestPlayer(transform.position, FleeDistance);
                bool fleeing = zdo.GetFloat(GoneKey, 0) > 0;
                if (player && !fleeing && Flees) { zdo.Set(GoneKey, (float)ZNet.instance.GetTimeSeconds() + VanishDelay); fleeing = true; }
                if (!fleeing) { ai.StopMoving(); return; }
                var from = player ? player.transform.position : (Player.GetClosestPlayer(transform.position, 80f)?.transform.position ?? transform.position - transform.forward);
                ai.Flee(dt, from);
            }
            internal void Hit() { if (view && view.IsOwner() && view.GetZDO().GetFloat(GoneKey, 0) > 0) view.GetZDO().Set(GoneKey, (float)ZNet.instance.GetTimeSeconds() + VanishDelay); }
        }

        [HarmonyPatch(typeof(MonsterAI), nameof(MonsterAI.UpdateAI))]
        private static class Think
        {
            private static bool Prefix(MonsterAI __instance, float dt, ref bool __result)
            {
                var brain = __instance.GetComponent<Brain>(); if (!brain) return true;
                // The base update still runs (timers, alert state) without the monster behaviour.
                if (!__instance.m_nview.IsOwner()) { __result = false; return false; }
                brain.Think(__instance, dt); __result = true; return false;
            }
        }

        [HarmonyPatch(typeof(Character), nameof(Character.ApplyDamage))]
        private static class Hurt
        {
            private static void Postfix(Character __instance) { var b = __instance.GetComponent<Brain>(); if (b) b.Hit(); }
        }

        // Loot, dropped by the owner as it dies.
        [HarmonyPatch(typeof(Character), nameof(Character.OnDeath))]
        private static class Loot
        {
            private static void Prefix(Character __instance)
            {
                if (!__instance.GetComponent<Brain>() || !__instance.m_nview || !__instance.m_nview.IsOwner()) return;
                var at = __instance.GetCenterPoint();
                var coins = ZNetScene.instance.GetPrefab("Coins");
                int total = UnityEngine.Random.Range(250, 351);
                while (coins && total > 0) { int n = Mathf.Min(total, UnityEngine.Random.Range(5, 11)); total -= n; Drop(coins, at, n); }
                var biome = Heightmap.FindBiome(at);
                string[] valuables = biome == Heightmap.Biome.Meadows || biome == Heightmap.Biome.BlackForest ? new[] { "Amber", "AmberPearl" }
                    : biome == Heightmap.Biome.Swamp || biome == Heightmap.Biome.Mountain ? new[] { "Amber", "AmberPearl", "Ruby" }
                    : new[] { "AmberPearl", "Ruby", "SilverNecklace" };
                int count = UnityEngine.Random.Range(2, 5);
                for (int i = 0; i < count; i++) { var p = ZNetScene.instance.GetPrefab(valuables[UnityEngine.Random.Range(0, valuables.Length)]); if (p) Drop(p, at, 1); }
            }
            static void Drop(GameObject prefab, Vector3 at, int stack)
            {
                var go = Object.Instantiate(prefab, at + UnityEngine.Random.insideUnitSphere * .4f, Quaternion.Euler(0, UnityEngine.Random.Range(0, 360f), 0));
                var item = go.GetComponent<ItemDrop>(); if (item) item.SetStack(stack);
                var body = go.GetComponent<Rigidbody>(); if (body) body.velocity = new Vector3(UnityEngine.Random.Range(-3f, 3f), UnityEngine.Random.Range(3f, 6f), UnityEngine.Random.Range(-3f, 3f));
            }
        }

        // Natural spawns: 0.5 % of ground mobs become a treasure goblin (not raids, flyers or swimmers, never in water).
        [HarmonyPatch(typeof(SpawnSystem), "Spawn")]
        private static class NaturalSpawn
        {
            private static void Prefix(SpawnSystem.SpawnData critter, Vector3 spawnPoint, bool eventSpawner, out GameObject __state)
            {
                __state = null;
                if (eventSpawner || critter == null || !critter.m_prefab || UnityEngine.Random.value >= SpawnChance) return;
                var c = critter.m_prefab.GetComponent<Character>();
                if (!c || c.m_flying || c.IsBoss() || !critter.m_prefab.GetComponent<MonsterAI>()) return;
                if (ZoneSystem.instance && spawnPoint.y < ZoneSystem.instance.m_waterLevel + .5f) return;
                var goblin = ZNetScene.instance ? ZNetScene.instance.GetPrefab(Normal) : null; if (!goblin) return;
                __state = critter.m_prefab; critter.m_prefab = goblin;
            }
            private static void Postfix(SpawnSystem.SpawnData critter, GameObject __state) { if (__state) critter.m_prefab = __state; }
            private static Exception Finalizer(SpawnSystem.SpawnData critter, GameObject __state, Exception __exception) { if (__state && critter != null) critter.m_prefab = __state; return __exception; }
        }
    }
}
