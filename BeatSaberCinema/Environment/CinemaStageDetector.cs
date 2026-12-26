using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BeatSaberCinema
{
	internal static class CinemaStageDetector
	{
		private static readonly ConcurrentDictionary<(string folder, string characteristic, string difficulty), bool>
			Cache = new ConcurrentDictionary<(string, string, string), bool>();

		internal static void Clear() => Cache.Clear();

		internal static bool UsesScreen(string folder, string characteristic, string difficulty)
		{
			return Cache.GetOrAdd((folder, characteristic, difficulty), key =>
			{
				var info = JObject.Parse(File.ReadAllText(Path.Combine(key.folder, "Info.dat")));
				string? file = FindFile(info, key.characteristic, key.difficulty);
				// Never follow a map-supplied path outside the level folder.
				if (string.IsNullOrEmpty(file) || Path.GetFileName(file) != file ||
				    !file!.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)) return false;

				var path = Path.Combine(key.folder, file);
				return (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 &&
				       HasScreenControl(File.ReadAllText(path));
			});
		}

		private static string? FindFile(JObject info, string characteristic, string difficulty)
		{
			if (info["_difficultyBeatmapSets"] is JArray sets)
			{
				var set = sets.OfType<JObject>().FirstOrDefault(s =>
					(string?)s["_beatmapCharacteristicName"] == characteristic);
				var beatmap = set?["_difficultyBeatmaps"]?.OfType<JObject>().FirstOrDefault(b =>
					(string?)b["_difficulty"] == difficulty);
				return (string?)beatmap?["_beatmapFilename"];
			}

			var entry = info["difficultyBeatmaps"]?.OfType<JObject>().FirstOrDefault(b =>
				(string?)b["characteristic"] == characteristic && (string?)b["difficulty"] == difficulty);
			return (string?)entry?["beatmapDataFilename"];
		}

		internal static bool HasScreenControl(string json)
		{
			// Avoid parsing note arrays for the common case of an ordinary video.
			if (json.IndexOf("Cinema", StringComparison.OrdinalIgnoreCase) < 0) return false;
			using var reader = new JsonTextReader(new StringReader(json)) { MaxDepth = 64 };
			while (reader.Read())
			{
				if (reader.TokenType != JsonToken.StartArray || reader.Depth != 2 ||
				    (reader.Path != "customData.environment" && reader.Path != "_customData._environment")) continue;
				while (reader.Read() && reader.TokenType != JsonToken.EndArray)
				{
					if (reader.TokenType == JsonToken.StartObject)
					{
						if (ControlsScreen(JObject.Load(reader))) return true;
						continue;
					}
					reader.Skip();
				}
			}
			return false;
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
