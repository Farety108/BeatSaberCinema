using System;
using System.Collections.Generic;
using System.IO;
using IPA.Utilities;
using Newtonsoft.Json;

namespace BeatSaberCinema
{
	internal enum MapEnvironmentMode { Global, Default, Smart, Force }
	internal enum ScreenMode { Mapper, Default, Custom }

	internal sealed class MapOptions
	{
		public MapEnvironmentMode Environment;
		public ScreenMode Screen;
		public int X;
		public int Y = 6;
		public int Z = 50;
		public int Height = 16;
		public int? OffsetMs;

		internal MapOptions Copy() => (MapOptions)MemberwiseClone();
		internal bool? Mode => Environment switch
		{
			MapEnvironmentMode.Default => false,
			MapEnvironmentMode.Smart => null,
			MapEnvironmentMode.Force => true,
			_ => SettingsStore.Instance.OverrideEnvironment
		};
	}

	internal static class MapOverrides
	{
		internal static string Folder => Path.Combine(UnityGame.InstallPath, "UserData", "Cinema");
		private static string FileName => Path.Combine(Folder, "MapOverrides.json");
		private static Dictionary<string, MapOptions>? _maps;

		private static Dictionary<string, MapOptions> Load()
		{
			if (_maps != null) return _maps;
			var maps = File.Exists(FileName)
				? JsonConvert.DeserializeObject<Dictionary<string, MapOptions>>(File.ReadAllText(FileName),
					new JsonSerializerSettings { TypeNameHandling = TypeNameHandling.None, MaxDepth = 8 })
				: new Dictionary<string, MapOptions>();
			if (maps == null || maps.ContainsValue(null!)) throw new InvalidDataException("Invalid map preferences");
			foreach (var value in maps.Values)
			{
				if (!Enum.IsDefined(typeof(MapEnvironmentMode), value.Environment) ||
					!Enum.IsDefined(typeof(ScreenMode), value.Screen) ||
					value.X < -100 || value.X > 100 || value.Y < -50 || value.Y > 100 ||
					value.Z < 5 || value.Z > 200 || value.Height < 1 || value.Height > 100)
					throw new InvalidDataException("Invalid screen or environment settings");
			}
			return _maps = maps;
		}

		internal static MapOptions Read(string? id)
		{
			try
			{
				if (!string.IsNullOrEmpty(id) && Load().TryGetValue(id!, out var options)) return options.Copy();
			}
			catch (Exception e) { Log.Warn(e); }
			return new MapOptions();
		}

		internal static bool Save(string? id, MapOptions? options)
		{
			if (string.IsNullOrEmpty(id)) return false;
			try
			{
				var maps = new Dictionary<string, MapOptions>(Load());
				if (options == null) maps.Remove(id!);
				else maps[id!] = options.Copy();
				Directory.CreateDirectory(Folder);
				var temp = FileName + ".tmp";
				File.WriteAllText(temp, JsonConvert.SerializeObject(maps, Formatting.Indented));
				if (File.Exists(FileName)) File.Replace(temp, FileName, FileName + ".bak");
				else File.Move(temp, FileName);
				_maps = maps;
				return true;
			}
			catch (Exception e) { Log.Warn(e); return false; }
		}
	}
}
