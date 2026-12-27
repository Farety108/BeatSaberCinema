using System;
using System.Linq;
using HarmonyLib;
using JetBrains.Annotations;

namespace BeatSaberCinema.Patches
{
	[HarmonyPatch]
	[UsedImplicitly]
	internal static class StandardLevelScenesTransitionSetupDataSOInit
	{
		[UsedImplicitly]
		private static System.Reflection.MethodInfo TargetMethod() => AccessTools.GetDeclaredMethods(typeof(StandardLevelScenesTransitionSetupDataSO))
			.Single(m => m.Name == "Init" && m.GetParameters().Any(p => p.ParameterType == typeof(IBeatmapLevelData)));

		// Compatible environments from Kevga's Cinema, used by Default only.
		private static readonly string[] Compatible =
		{
			"BigMirrorEnvironment", "OriginsEnvironment", "BTSEnvironment", "KDAEnvironment",
			"RocketEnvironment", "DragonsEnvironment", "Dragons2Environment", "LinkinParkEnvironment",
			"KaleidoscopeEnvironment", "GlassDesertEnvironment", "MonstercatEnvironment",
			"CrabRaveEnvironment", "SkrillexEnvironment", "WeaveEnvironment", "PyroEnvironment",
			"EDMEnvironment", "LizzoEnvironment"
		};

		// Run after Chroma has applied its own override policy.
		[UsedImplicitly]
		[HarmonyPriority(Priority.Last)]
		public static void Prefix(BeatmapLevel beatmapLevel, BeatmapKey beatmapKey, EnvironmentsListModel environmentsListModel,
			IBeatmapLevelData? beatmapLevelData, ref OverrideEnvironmentSettings overrideEnvironmentSettings)
		{
			try
			{
				PlaybackController.Instance.SceneTransitionInitCalled();
				VideoMenu.Instance?.SetSelectedLevel(beatmapLevel);
				var video = PlaybackController.Instance.VideoConfig;
				if (video == null) return;
				video.UseFrontScreen = false;
				var settings = SettingsStore.Instance;
				if (!settings.PluginEnabled || settings.ForceDisableEnvironmentOverrides ||
				    (!video.IsPlayable && video.forceEnvironmentModifications != true)) return;

				var mode = settings.OverrideEnvironment;
				bool hiddenSource = video.screenPosition?.z < 0 && !(video.additionalScreens?.Length > 0);
				bool preserveStage = false;
				if (mode == null && video.IsOfficialConfig && !beatmapLevel.hasPrecalculatedData && InstalledMods.Chroma)
				{
					// When map data isn't ready, avoid overriding a mapper stage on a guess.
					var controlled = CinemaStageDetector.UsesScreen(beatmapLevel, beatmapKey, beatmapLevelData);
					preserveStage = controlled ?? (video.EnvironmentModified || video.environmentName != null || video.additionalScreens?.Length > 0);
				}

				if (mode == false || preserveStage)
				{
					if (!string.IsNullOrEmpty(video.environmentName))
					{
						var configured = environmentsListModel.GetEnvironmentInfoBySerializedName(video.environmentName!);
						if (configured != null)
						{
							overrideEnvironmentSettings = Override(configured);
							Log.Info($"Cinema selected configured environment {configured.serializedName}");
							return;
						}
					}
					if (video.EnvironmentModified || preserveStage)
					{
						overrideEnvironmentSettings = null!;
						Log.Info(preserveStage ? "Smart Big Mirror: preserving CinemaScreen stage" : "Default: preserving modified stage");
						return;
					}
				}

				var mapName = MapEnvironment(beatmapLevel, beatmapKey);
				var map = environmentsListModel.GetEnvironmentInfoBySerializedName(mapName);
				if (map == null) return;
				if (mode == false)
				{
					if (overrideEnvironmentSettings?.overrideEnvironments == true)
					{
						var player = overrideEnvironmentSettings.GetOverrideEnvironmentInfoForType(map.environmentType);
						if (player != null && Compatible.Contains(player.serializedName)) return;
					}
					if (Compatible.Contains(map.serializedName))
					{
						overrideEnvironmentSettings = null!;
						return;
					}
				}

				var mirror = environmentsListModel.GetEnvironmentInfoBySerializedName("BigMirrorEnvironment");
				if (mirror == null || !Equals(map.environmentType, mirror.environmentType)) return;

				overrideEnvironmentSettings = Override(mirror);
				// Changing the environment disables Chroma's map-specific duplicates.
				// Only replace a hidden source for this play; never rewrite cinema-video.json.
				video.UseFrontScreen = hiddenSource && video.IsPlayable &&
					(map.serializedName != mirror.serializedName || !InstalledMods.Chroma);
				Log.Info($"Big Mirror requested for {map.serializedName}, front screen: {video.UseFrontScreen}");
			}
			catch (Exception error)
			{
				Log.Warn(error);
			}
		}

		private static OverrideEnvironmentSettings Override(EnvironmentInfoSO environment)
		{
			var result = new OverrideEnvironmentSettings { overrideEnvironments = true };
			result.SetEnvironmentInfoForType(environment.environmentType, environment);
			return result;
		}

		private static string MapEnvironment(BeatmapLevel level, BeatmapKey key) =>
			level.GetEnvironmentName(key.beatmapCharacteristic, key.difficulty);
	}

	[HarmonyPatch]
	[UsedImplicitly]
	internal static class MissionLevelScenesTransitionSetupDataSOInit
	{
		[UsedImplicitly]
		private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods() =>
			AccessTools.GetDeclaredMethods(typeof(MissionLevelScenesTransitionSetupDataSO)).Where(m => m.Name == "Init");

		// Missions on this version have no environment override argument.
		[UsedImplicitly]
		private static void Prefix(BeatmapLevel beatmapLevel)
		{
			try
			{
				PlaybackController.Instance.SceneTransitionInitCalled();
				VideoMenu.Instance?.SetSelectedLevel(beatmapLevel);
				var video = PlaybackController.Instance.VideoConfig;
				if (video != null) video.UseFrontScreen = false;
			}
			catch (Exception error)
			{
				Log.Warn(error);
			}
		}
	}

	[HarmonyPatch]
	[UsedImplicitly]
	internal static class StandardLevelWithoutData
	{
		[UsedImplicitly]
		private static System.Reflection.MethodInfo TargetMethod() => AccessTools.GetDeclaredMethods(typeof(StandardLevelScenesTransitionSetupDataSO))
			.Single(m => m.Name == "Init" && m.GetParameters().All(p => p.ParameterType != typeof(IBeatmapLevelData)));

		[UsedImplicitly]
		[HarmonyPriority(Priority.Last)]
		private static void Prefix(BeatmapLevel beatmapLevel, BeatmapKey beatmapKey, EnvironmentsListModel environmentsListModel,
			ref OverrideEnvironmentSettings overrideEnvironmentSettings)
		{
			StandardLevelScenesTransitionSetupDataSOInit.Prefix(beatmapLevel, beatmapKey, environmentsListModel, null, ref overrideEnvironmentSettings);
		}
	}
}
