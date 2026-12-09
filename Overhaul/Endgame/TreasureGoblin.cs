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
        internal const bool Flees = true;
        internal const float SpawnChance = .005f, VanishDelay = 30f, FleeDistance = 20f, RunSpeed = 8.5f, PresenceRange = 60f;
        const string GoneKey = "overhaul_tg_gone", VanishRpc = "Overhaul_TreasureGoblinVanish", GobletRpc = "Overhaul_TreasureGoblinGoblet", HitLaughRpc = "Overhaul_TreasureGoblinHitLaugh";
        // Goblet throw: at a player within 8 m, every 10 s at most; the goblet leaves the hand at the release and is back 1.2 s later.
        internal const string Goblet = "Overhaul_TreasureGoblet";
        internal const float ThrowRelease = .55f, GobletBack = 1.2f, ThrowSpeed = 22f;
        static string throwTrigger = "";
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
            MakeGoblet(bundle.LoadAsset<GameObject>("TreasureGoblin_GobletThrown"));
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

        // The thrown goblet: the projectile of the goblin's own spear throw (sounds, hit effects), its spear swapped for the
        // goblet spinning; it stays a few seconds where it lands and can never be picked up. The throw animation is the spear's.
        static void MakeGoblet(GameObject look)
        {
            var spear = PrefabManager.Instance.GetPrefab("GoblinSpear")?.GetComponent<ItemDrop>();
            var attack = spear ? spear.m_itemData.m_shared.m_attack : null;
            if (attack == null || !attack.m_attackProjectile || !look) { Log.LogError("Treasure goblin: GoblinSpear projectile or thrown goblet missing"); return; }
            throwTrigger = attack.m_attackAnimation;
            var prefab = PrefabManager.Instance.CreateClonedPrefab(Goblet, attack.m_attackProjectile);
            var projectile = prefab.GetComponent<Projectile>();
            projectile.m_spawnOnHit = null; projectile.m_respawnItemOnHit = false; projectile.m_spawnItem = null; projectile.m_spawnOnTtl = false;
            projectile.m_stayAfterHitStatic = false; projectile.m_stayAfterHitDynamic = false; projectile.m_stayTTL = 0f; projectile.m_ttl = 4f;  // gone on any hit
            projectile.m_rotateVisual = 900f; projectile.m_gravity = 0f;  // straight at the player
            var holder = projectile.m_visual ? projectile.m_visual.transform : prefab.transform;
            foreach (var r in holder.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            var cup = Object.Instantiate(look, holder, false); cup.name = "Goblet";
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
            Character character; ZNetView view; AudioSource audio; float nextLaugh, nextCheck, throwing; bool vanishing, heard; Player target;
            void Awake()
            {
                character = GetComponent<Character>(); view = GetComponent<ZNetView>();
                if (view && view.IsValid())
                {
                    view.Register(VanishRpc, sender => OnVanish());
                    view.Register<bool>(GobletRpc, (sender, inHand) => ShowGoblet(inHand));
                    view.Register(HitLaughRpc, sender => Laugh(HitLaugh));
                }
            }
            AudioSource Audio()
            {
                if (audio) return audio;
                audio = gameObject.AddComponent<AudioSource>(); audio.spatialBlend = 1; audio.minDistance = 6; audio.maxDistance = 60;
                audio.rolloffMode = AudioRolloffMode.Linear; audio.dopplerLevel = 0;
                // Dry: no reverb zone or mixer reverb on the laughs (they came out with an echo).
                audio.bypassReverbZones = true; audio.reverbZoneMix = 0;
                audio.outputAudioMixerGroup = DryGroup();
                return audio;
            }
            static UnityEngine.Audio.AudioMixerGroup dry; static bool dryLooked;
            internal static UnityEngine.Audio.AudioMixerGroup DryGroup()
            {
                if (dryLooked) return dry; if (!AudioMan.instance) return null; dryLooked = true;
                var groups = AudioMan.instance.m_masterMixer.FindMatchingGroups("");
                Log.LogInfo("Treasure goblin: mixer groups " + string.Join(", ", groups.Select(g => g.name)));
                dry = groups.FirstOrDefault(g => g.name.IndexOf("noreverb", StringComparison.OrdinalIgnoreCase) >= 0 || g.name.IndexOf("dry", StringComparison.OrdinalIgnoreCase) >= 0)
                      ?? groups.FirstOrDefault(g => g.name == "SFX");
                return dry;
            }
            internal void Laugh(AudioClip clip) { if (clip && !(ZNet.instance && ZNet.instance.IsDedicated())) Audio().PlayOneShot(clip); }
            void Update()
            {
                if (vanishing || !character || character.IsDead()) return;
                // Presence laugh: at once when the local player comes within 60 m, then every 8 to 12 s while they stay in range.
                var me = Player.m_localPlayer;
                bool inRange = me && (me.transform.position - transform.position).sqrMagnitude <= PresenceRange * PresenceRange;
                if (inRange && (!heard || Time.time >= nextLaugh) && Laughs.Length > 0)
                { nextLaugh = Time.time + UnityEngine.Random.Range(8f, 12f); Laugh(Laughs[UnityEngine.Random.Range(0, Laughs.Length)]); }
                heard = inRange;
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
                    a.outputAudioMixerGroup = DryGroup(); a.bypassReverbZones = true; a.reverbZoneMix = 0; a.Play(); Destroy(go, 4);
                }
                foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            }
            // The goblet in the hand hidden while it flies; back with a burst of the aura's sparks.
            void ShowGoblet(bool inHand)
            {
                var cup = transform.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == "Goblet"); if (cup) cup.enabled = inHand;
                if (!inHand) return;
                foreach (var ps in GetComponentsInChildren<ParticleSystem>()) if (ps.name == "Sparks") ps.Emit(40);
            }
            void Release()
            {
                if (!character || character.IsDead() || !target || vanishing) return;
                Face(target); view.InvokeRPC(ZNetView.Everybody, GobletRpc, false);
                var prefab = ZNetScene.instance.GetPrefab(Goblet); if (!prefab) return;
                var hand = transform.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == "RightHand");
                Vector3 from = hand ? hand.position : character.GetCenterPoint() + transform.forward * .5f;
                Vector3 aim = target.GetHeadPoint();
                var projectile = Instantiate(prefab, from, Quaternion.LookRotation(aim - from)).GetComponent<Projectile>();
                Vector3 velocity = (aim - from).normalized * ThrowSpeed;
                var hit = new HitData { m_dodgeable = true, m_blockable = false, m_staggerMultiplier = 100f, m_pushForce = 4f };
                hit.m_damage.m_blunt = 5f; hit.SetAttacker(character);
                projectile.Setup(character, velocity, -1f, hit, null, null);
                Invoke(nameof(GobletBackInHand), GobletBack);
            }
            // Turned straight to the player (no slow AI turn), on the ground plane.
            void Face(Player p)
            {
                if (!p) return; var d = p.transform.position - transform.position; d.y = 0; if (d.sqrMagnitude < .01f) return;
                transform.rotation = Quaternion.LookRotation(d); character.SetLookDir(d.normalized, 0);
            }
            // A clear straight line from chest height to the player's head: nothing solid (terrain, rocks, trees, buildings) between.
            static int blockers = -1;
            bool Clear(Player p)
            {
                if (blockers < 0) blockers = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain", "vehicle");
                Vector3 from = character.GetCenterPoint(), to = p.GetHeadPoint();
                return !Physics.Linecast(from, to, blockers, QueryTriggerInteraction.Ignore);
            }
            void GobletBackInHand() { if (view && view.IsValid()) view.InvokeRPC(ZNetView.Everybody, GobletRpc, true); }
            void Remove() { if (view && view.IsValid() && view.IsOwner()) ZNetScene.instance.Destroy(gameObject); }
            // Owner: idle until a player comes near, then flee for good; the 30 s start at the first flight.
            internal void Think(MonsterAI ai, float dt)
            {
                if (vanishing) { ai.StopMoving(); return; }
                var zdo = view.GetZDO();
                // Throwing: stands still facing its target only until the goblet leaves the hand.
                if (Time.time < throwing) { ai.StopMoving(); Face(target); return; }
                var player = Player.GetClosestPlayer(transform.position, FleeDistance);
                bool fleeing = zdo.GetFloat(GoneKey, 0) > 0;
                if (player && !fleeing && Flees)
                {
                    // First reaction on detection: one goblet throw if the line is clear, then flee at once.
                    zdo.Set(GoneKey, (float)ZNet.instance.GetTimeSeconds() + VanishDelay); fleeing = true;
                    if (!player.IsDead() && !string.IsNullOrEmpty(throwTrigger) && Clear(player))
                    {
                        target = player; throwing = Time.time + ThrowRelease;
                        ai.StopMoving(); Face(target);
                        character.GetZAnim()?.SetTrigger(throwTrigger);
                        Invoke(nameof(Release), ThrowRelease);
                        return;
                    }
                }
                if (!fleeing) { ai.StopMoving(); return; }
                var from = player ? player.transform.position : (Player.GetClosestPlayer(transform.position, 80f)?.transform.position ?? transform.position - transform.forward);
                if (!ai.IsAlerted()) ai.SetAlerted(true);  // native Flee only runs when alerted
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

        // The goblet on a player: a dash dodges it (like a roll); a hit cancels the player's dash, staggers them (the
        // native stagger interrupts attack, block and run) and makes the goblin laugh as it goes.
        [HarmonyPatch(typeof(Character), "RPC_Damage")]
        private static class GobletHit
        {
            private static bool Prefix(Character __instance, HitData hit)
            {
                if (!(__instance is Player player) || player != Player.m_localPlayer || hit == null) return true;
                var goblin = hit.GetAttacker(); if (!goblin || !goblin.GetComponent<Brain>()) return true;
                if (DynamicCombat.IsDashing(player)) return false;
                if (player.IsDodgeInvincible()) return true;
                DynamicCombat.CancelDash(player);
                goblin.m_nview.InvokeRPC(ZNetView.Everybody, HitLaughRpc);
                return true;
            }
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

        // Only players matter to the goblin: other monsters, animals and tamed creatures never see it as an enemy (and vice versa).
        [HarmonyPatch(typeof(BaseAI), nameof(BaseAI.IsEnemy), typeof(Character), typeof(Character))]
        private static class Ignored
        {
            private static void Postfix(Character a, Character b, ref bool __result)
            {
                if (__result && (Is(a) && !b.IsPlayer() || Is(b) && !a.IsPlayer())) __result = false;
            }
        }

        // Natural spawns: 0.5 % of ground creatures (monsters and animals) become a treasure goblin, from the world spawner,
        // the spawning roots/stones (SpawnArea) and the fixed creature spawners of locations. Never raids, flyers, bosses or deep water.
        static bool Eligible(GameObject prefab)
        {
            var c = prefab ? prefab.GetComponent<Character>() : null;
            return c && !c.m_flying && !c.IsBoss() && !c.GetComponent<Brain>() && prefab.GetComponent<BaseAI>();
        }
        static GameObject Roll(GameObject prefab, Vector3? at)
        {
            if (UnityEngine.Random.value >= SpawnChance || !Eligible(prefab)) return null;
            if (at.HasValue && ZoneSystem.instance && at.Value.y < ZoneSystem.instance.m_waterLevel - 1f) return null;
            return ZNetScene.instance ? ZNetScene.instance.GetPrefab(Normal) : null;
        }

        [HarmonyPatch(typeof(SpawnSystem), "Spawn")]
        private static class NaturalSpawn
        {
            private static void Prefix(SpawnSystem.SpawnData critter, Vector3 spawnPoint, bool eventSpawner, out GameObject __state)
            {
                __state = null;
                if (eventSpawner || critter == null) return;
                var goblin = Roll(critter.m_prefab, spawnPoint); if (!goblin) return;
                __state = critter.m_prefab; critter.m_prefab = goblin;
            }
            private static void Postfix(SpawnSystem.SpawnData critter, GameObject __state) { if (__state) critter.m_prefab = __state; }
            private static Exception Finalizer(SpawnSystem.SpawnData critter, GameObject __state, Exception __exception) { if (__state && critter != null) critter.m_prefab = __state; return __exception; }
        }

        // Spawning roots / stones: the chosen entry is swapped for a copy holding the goblin (levels kept), the list is untouched.
        [HarmonyPatch(typeof(SpawnArea), "SelectWeightedPrefab")]
        private static class AreaSpawn
        {
            private static void Postfix(ref SpawnArea.SpawnData __result)
            {
                if (__result == null) return;
                var goblin = Roll(__result.m_prefab, null); if (!goblin) return;
                __result = new SpawnArea.SpawnData { m_prefab = goblin, m_weight = __result.m_weight, m_minLevel = __result.m_minLevel, m_maxLevel = __result.m_maxLevel };
            }
        }

        // Fixed creature spawners (camps, dungeons, ruins): one spawn swapped, the spawner keeps its own creature afterwards.
        [HarmonyPatch(typeof(CreatureSpawner), "Spawn")]
        private static class FixedSpawn
        {
            private static void Prefix(CreatureSpawner __instance, out GameObject __state)
            {
                __state = null;
                var goblin = Roll(__instance.m_creaturePrefab, __instance.transform.position); if (!goblin) return;
                __state = __instance.m_creaturePrefab; __instance.m_creaturePrefab = goblin;
            }
            private static void Postfix(CreatureSpawner __instance, GameObject __state) { if (__state) __instance.m_creaturePrefab = __state; }
            private static Exception Finalizer(CreatureSpawner __instance, GameObject __state, Exception __exception) { if (__state) __instance.m_creaturePrefab = __state; return __exception; }
        }
    }
}
