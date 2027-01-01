using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BeatSaberCinema
{
	[Flags]
	internal enum StageControl { None = 0, Screen = 1, Copies = 2, Animated = 4 }

	internal static class CinemaStageDetector
	{
		private static readonly ConcurrentDictionary<BeatmapKey, StageControl> Cache = new ConcurrentDictionary<BeatmapKey, StageControl>();

		internal static void Clear() => Cache.Clear();

		internal static StageControl? Inspect(BeatmapLevel level, BeatmapKey key, IBeatmapLevelData? data)
		{
			if (Cache.TryGetValue(key, out var cached)) return cached;
			try
			{
				// SongCore owns difficulty I/O. Use the transition data or the game's loaded level cache.
				if (data == null && VideoLoader.BeatmapLevelsModel.levelLoader is BeatmapLevelLoader loader &&
				    loader._loadedBeatmapLevelDataCache.TryGetFromCache(level.levelID, out var loaded))
					data = loaded;

				var json = data?.GetBeatmapString(key);
				if (string.IsNullOrEmpty(json)) return null;
				var result = Analyze(json!);
				Cache[key] = result;
				return result;
			}
			catch (Exception error)
			{
				Log.Warn($"Smart Big Mirror: missing data for {level.levelID} {key.difficulty}: {error.Message}");
				return null;
			}
		}

		internal static StageControl Analyze(string json)
		{
			// Avoid parsing note arrays for the common case of an ordinary video.
			if (json.IndexOf("Cinema", StringComparison.OrdinalIgnoreCase) < 0) return StageControl.None;
			var result = StageControl.None;
			using var reader = new JsonTextReader(new StringReader(json)) { MaxDepth = 64 };
			while (reader.Read())
			{
				if (reader.TokenType != JsonToken.StartArray || reader.Depth != 2 ||
				    (reader.Path != "customData.environment" && reader.Path != "_customData._environment")) continue;
				while (reader.Read() && reader.TokenType != JsonToken.EndArray)
				{
					if (reader.TokenType == JsonToken.StartObject)
					{
						var entry = JObject.Load(reader);
						if (!ControlsScreen(entry)) continue;
						result |= StageControl.Screen;
						if ((int?)(entry["duplicate"] ?? entry["_duplicate"]) > 0) result |= StageControl.Copies;
						else if ((entry["track"] ?? entry["_track"] ?? entry["active"] ?? entry["_active"]) != null)
							result |= StageControl.Animated;
						continue;
					}
					reader.Skip();
				}
			}
			return result;
		}

		private static readonly string[] Actions =
		{
			"duplicate", "track", "position", "localPosition", "rotation", "localRotation", "scale", "active"
		};

		private static bool ControlsScreen(JObject item)
		{
			string? id = (string?)(item["id"] ?? item["_id"]);
			if (id == null || id.Length > 512 || id.IndexOf("Cinema", StringComparison.OrdinalIgnoreCase) < 0)
				return false;
			if (!item.Properties().Any(p => Actions.Contains(p.Name.TrimStart('_')))) return false;

			string? method = (string?)(item["lookupMethod"] ?? item["_lookupMethod"]);
			if (method != "Regex") return id == "CinemaScreen" || id.EndsWith(".CinemaScreen", StringComparison.Ordinal);
			try
			{
				var pattern = new Regex(id, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(10));
				return pattern.IsMatch("CinemaScreen") || pattern.IsMatch("Environment.[0]CinemaScreen");
			}
			catch (ArgumentException) { return false; }
			catch (RegexMatchTimeoutException) { return false; }
		}
	}
}
