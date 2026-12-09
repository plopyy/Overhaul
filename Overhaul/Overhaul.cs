using BepInEx;
using HarmonyLib;
using Overhaul.Utility;
using System.Reflection;

namespace Overhaul
{
	[BepInPlugin("plopyy.valheim.Overhaul", "Overhaul", BuildVersion.Value)]
	[BepInDependency("com.jotunn.jotunn")]
        [BepInDependency("Menthus.bepinex.plugins.BetterTrader", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("maximods.valheim.multicraft", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("redseiko.valheim.chatter", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("redseiko.valheim.searscatalog", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.github.abearcodes.valheim.simplerecycling", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("org.bepinex.plugins.jewelcrafting", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInIncompatibility("randyknapp.mods.auga")]
    [BepInIncompatibility("advize.PlantEasily")]
    [BepInIncompatibility("yay.spikehimself.xportal")]
    [BepInIncompatibility("com.sweetgiorni.anyportal")]
    [BepInIncompatibility("randyknapp.mods.equipmentandquickslots")]
    [BepInIncompatibility("Azumatt.AzuExtendedPlayerInventory")]
    [BepInIncompatibility("aedenthorn.ExtendedPlayerInventory")]
    [BepInIncompatibility("shudnal.ExtraSlots")]
    [BepInIncompatibility("com.bruce.valheim.comfyquickslots")]
    [BepInDependency("moreslots", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("randyknapp.mods.epicloot", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("ishid4.mods.betterarchery", BepInDependency.DependencyFlags.SoftDependency)]
    [Jotunn.Utils.NetworkCompatibility(Jotunn.Utils.CompatibilityLevel.EveryoneMustHaveMod, Jotunn.Utils.VersionStrictness.Patch)]
	public class Overhaul : BaseUnityPlugin
	{
        private Harmony _harmony;
        public const string ConfigFile = "OverhaulConfig";

		public void Awake()
		{
			IntegratedUi.LoadDependencies();
            Initialize();
        }

        // Mono resolves referenced types before executing a method. Keep the
        // embedded UI types out of Awake until their assemblies are loaded.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void Initialize()
        {
            Log.Init(base.Logger);
			OverhaulConfig.Bind(base.Config);
            AlterItemStat.Initialize();
            Leveling.LevelingConfig.Initialize();
            if (Features.Classes) Leveling.ClassSkillConfig.Initialize();
            Leveling.ClassSkills.Initialize();
            AI.MobBehaviorConfig.Initialize();
            AugaUnity.ComplexTooltip.FoodDuration = Leveling.NutritionDuration.Preview;
            AugaUnity.ComplexTooltip.AppearanceName = Transmog.Transmog.LookName;
            Effects.CharacterSheetData.Initialize();
            AugaUnity.ComplexTooltip.ElementStatBonus = (player, stat) => Leveling.LevelingEffects.Bonus(player, stat);
            AugaUnity.ComplexTooltip.StaffShield = DynamicCombat.StaffShieldAbsorb;
            AugaUnity.ComplexTooltip.HasProjectileStat = player =>
            {
                var state=Leveling.LevelingEffects.State(player);
                return state!=null && state.Ready && state.Data.AllocatedStats.TryGetValue("projectile",out int points) && points>0;
            };
            Dungeons.BossDungeonLayout.Initialize();
            Dungeons.BossEncounter.Initialize();
            TarDrain.Initialize();
            DvergerCirclet.Initialize();
            if (Features.Magic) Magic.StaffModels.Initialize();
            if (Features.Magic) Magic.MageMysticSet.Initialize();
            Dyes.DyeItems.Initialize();
            if (Features.Magic) Magic.SpellSystem.Initialize();
            if (Features.Magic) Magic.EitrFoods.Initialize();
            if (Features.Magic) Magic.GrimoireStand.Initialize();
            Utility.ShutdownTrace.Initialize();
            Effects.EffectConfig.Initialize();
            Effects.Resistances.Initialize();
            HuginTips.Initialize();
            Rarity.RarityConfig.Initialize();
            Rarity.ItemRarity.Initialize();
            Rarity.EnchantTable.Initialize();
            Endgame.TreasureGoblin.Initialize();
            Currency.WalletStrip.Initialize();
            Currency.TreasureChest.Initialize();
            Rarity.MythicVfx.Initialize();
            if (Features.Magic) Magic.SpellVfx.Initialize();
            Storage.FeedingTrough.Initialize();
            Storage.FrostShieldGenerator.Initialize();
            Storage.CharcoalKilnWoods.Initialize();
            Patches.WoodenArrowRecipe.Initialize();
            Storage.ProductionClock.Initialize();
			StaffShieldVfx.Initialize();
            DoPatching();
            Commands.AdminCommands.Initialize();
            Performance.PerfMonitor.Initialize();
			Log.LogInfo("Create Config values");
			OverhaulConfig.SyncManager();
            if (!UnityEngine.Application.isBatchMode && UnityEngine.SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                IntegratedUi.Start(base.Logger, gameObject);
            EquipmentAndQuickSlots.EquipmentAndQuickSlots.Initialize(base.Logger);
            Advize_PlantEasily.PlantEasily.Initialize(base.Logger);
            XPortal.XPortal.Initialize();
		}

        public void Update()
        {
            long start = Performance.PerfRecorder.Recording ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            XPortal.XPortal.Update(); if (Features.Classes) Leveling.ClassWindow.Tick(); if (Features.Magic) Magic.GrimoireWindow.Tick(); Dyes.DyeWindow.Tick(); Transmog.TransmogWindow.Tick(); Visuals.FarView.TreeSync.Tick(); EquipmentAndQuickSlots.EquipmentAndQuickSlots.Update(); Effects.Dots.Tick(); Rarity.IceShards.Tick(); Rarity.RavenThief.Tick();
            if (start != 0) Performance.PerfProfile.AddRoot("Overhaul.Update", System.Diagnostics.Stopwatch.GetTimestamp() - start);
        }

        public void LateUpdate()
        {
            Storage.ProductionClock.Tick();
            Persistence.GamePersistence.Tick();
            Storage.VehicleMarkers.Tick();
            Storage.CircletMist.Tick();
            EquipmentAndQuickSlots.EquipmentAndQuickSlots.LateUpdate();
            Commands.AdminCommands.Tick();
            Dungeons.DungeonRuntime.Tick();
            Dungeons.BossNativeMaterials.Tick();
            DynamicCombat.UpdateDodgeAttackSpeed();
            DynamicCombat.UpdateDodgeAura();
            DynamicCombat.UpdateAttackLocomotionPose();
            DynamicCombat.UpdateDodgeAttackBlend();
            DashAnimationPlayback.Update();
        }
		public void OnDestroy()
		{
            Persistence.GamePersistence.Close();
            XPortal.XPortal.Stop();
            Advize_PlantEasily.PlantEasily.Stop();
            Leveling.ClassWindow.Clear();
            Storage.VehicleMarkers.Clear();
            EquipmentAndQuickSlots.EquipmentAndQuickSlots.Stop();
            IntegratedUi.Stop();
            Commands.AdminCommands.Clear();
            TarDrain.Shutdown();
            DvergerCirclet.Shutdown();
            if (Features.Magic) Magic.StaffModels.Shutdown();
            if (Features.Magic) Magic.MageMysticSet.Shutdown();
            Dyes.DyeItems.Shutdown();
            Endgame.TreasureGoblin.Shutdown();
            Currency.WalletStrip.Shutdown();
            Currency.TreasureChest.Shutdown();
            Dyes.DyeWindow.Clear();
            Transmog.TransmogWindow.Clear();
            if (Features.Magic) Magic.SpellSystem.Shutdown();
            if (Features.Magic) Magic.EitrFoods.Shutdown();
            if (Features.Magic) Magic.GrimoireStand.Shutdown();
            Rarity.EnchantTable.Shutdown();
            Rarity.MythicVfx.Shutdown();
            if (Features.Magic) Magic.SpellVfx.Shutdown();
            Storage.FeedingTrough.Shutdown();
            Storage.FrostShieldGenerator.Shutdown();
            Storage.CharcoalKilnWoods.Shutdown();
            Patches.WoodenArrowRecipe.Shutdown();
            OverhaulConfig.StopSyncManager();
            Storage.ProductionClock.Shutdown();
            Dungeons.BossEncounter.Shutdown();
            Dungeons.BossDungeonLayout.Shutdown();
            Dungeons.BossNativeMaterials.Release();
            Dungeons.MistlandsBossRoom.Release();
            Dungeons.DungeonRuntime.ClearSession();
            DynamicCombat.StopDodgeAura();
			DynamicCombat.ReleaseAttackLocomotion();
            DashAnimationPlayback.Release();
            DashAnimationPose.Unload();
			StaffShieldVfx.Unload();
			_harmony?.UnpatchSelf();
		}

		public void DoPatching()
		{
            this._harmony = new Harmony("plopyy.valheim.Overhaul");
            foreach (var type in Assembly.GetExecutingAssembly().GetTypes())
                if (type.Namespace != null && (type.Namespace == "Overhaul" || type.Namespace.StartsWith("Overhaul.")))
                {
                    // Magic stays off except the strike warnings (registered RPC, played by nothing while magic is off).
                    if (!Features.Magic && type.Namespace == "Overhaul.Magic" && (type.DeclaringType ?? type) != typeof(Magic.Warnings)) continue;
                    if (!Features.Classes && (type.DeclaringType ?? type) == typeof(Leveling.ClassWindow)) continue;
                    // A patch that no longer fits the game (after a Valheim update) is reported and skipped; the others still apply.
                    try { _harmony.CreateClassProcessor(type).Patch(); }
                    catch (System.Exception e) { while (e.InnerException != null) e = e.InnerException; Log.LogError("Patch " + type.FullName + " not applied: " + e.GetType().Name + ": " + e.Message); }
                }
            //new Harmony(ConfigFile).PatchAll();
            Log.LogInfo(ConfigFile + " Patching complete");
		}
	}
}
