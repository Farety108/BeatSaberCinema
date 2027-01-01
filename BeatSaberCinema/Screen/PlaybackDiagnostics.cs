using System;
using System.IO;
using System.Linq;
using IPA.Loader;
using UnityEngine;

namespace BeatSaberCinema
{
	internal static class PlaybackDiagnostics
	{
		private static string _level = "";
		private static string _mode = "";
		private static string _map = "";
		internal static string Requested = "";
		private static string _actual = "";
		private static string _status = "No solo session yet";
		private static string _video = "";
		internal static bool PlaybackFailed;
		private static int _screens;
		private static double? _drift;
		private static float _nextSample;

		internal static void Begin(BeatmapLevel level, BeatmapKey key, bool? mode, string map)
		{
			_level = $"{level.levelID} / {key.beatmapCharacteristic.serializedName} / {key.difficulty}";
			_mode = mode == null ? "Smart Big Mirror" : mode.Value ? "Force Big Mirror" : "Default";
			_map = map;
			Requested = "Game";
			_actual = "Pending";
			PlaybackFailed = false;
			_status = "Loading";
			_video = "Waiting for video";
			_screens = 0;
			_drift = null;
			_nextSample = 0;
		}

		internal static void SceneReady(string environment, string status)
		{
			_actual = environment;
			_status = status;
			Sample(null);
		}

		internal static void Sample(double? drift)
		{
			if (_level.Length == 0 || (drift.HasValue && Time.unscaledTime < _nextSample)) return;
			_nextSample = Time.unscaledTime + 1;
			var video = PlaybackController.Instance.VideoPlayer;
			_screens = video.screenController.Screens.Count(s => s != null);
			_video = (video.IsPlaying ? "Playing" : video.Player.isPrepared ? "Ready" : "Waiting") +
				$" {video.Player.width}x{video.Player.height}";
			_drift = drift;
		}

		private static string Version(string id) =>
			PluginManager.EnabledPlugins.FirstOrDefault(p => p.Id == id)?.HVersion.ToString() ?? "off";

		internal static string Summary =>
			$"BS {Application.version}   Cinema {Version("BeatSaberCinema")}\n" +
			$"Chroma {Version("Chroma")}   Heck {Version("_Heck")}   SongCore {Version("SongCore")}\n" +
			$"{_mode}   {_status}\nMap: {_map}   Requested: {Requested}\nScene: {_actual}   Screens: {_screens}\n" +
			$"{(PlaybackFailed ? "Playback error" : _video)}   Drift: {(_drift.HasValue ? Math.Round(_drift.Value * 1000) + " ms" : "n/a")}";

		internal static string Export()
		{
			try
			{
				Directory.CreateDirectory(MapOverrides.Folder);
				File.WriteAllText(Path.Combine(MapOverrides.Folder, "Diagnostics.txt"),
					$"Last solo session: {_level}\n{Summary}\n");
				return "Saved to UserData/Cinema/Diagnostics.txt";
			}
			catch (Exception e) { Log.Warn(e); return "Unable to write report"; }
		}
	}
}
