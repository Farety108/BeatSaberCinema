using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace BeatSaberCinema
{
	public class DownloadController: YoutubeDLController
	{
		private static readonly Regex DownloadProgressRegex = new Regex(
			@"(?<percentage>\d+\.?\d*)%",
			RegexOptions.Compiled | RegexOptions.CultureInvariant
		);

		public event Action<VideoConfig>? DownloadProgress;
		public event Action<VideoConfig>? DownloadFinished;

		private readonly string[] _videoHosterWhitelist = {
			"https://www.youtube.com/",
			"https://www.dailymotion.com/",
			"https://www.facebook.com/",
			"https://www.bilibili.com/",
			"https://vimeo.com/"
		};

		internal sealed class Job
		{
			internal readonly VideoConfig Video;
			internal readonly string Destination;
			internal readonly VideoQuality.Mode Quality;
			internal volatile bool Cancel;
			internal volatile string? Error;
			internal volatile string? Line;
			internal int ExitCode = -1;
			internal readonly string TempDir;
			internal string Output => Path.Combine(TempDir, "video.mp4");

			internal Job(VideoConfig video, string destination, VideoQuality.Mode quality)
			{
				Video = video;
				Destination = destination;
				Quality = quality;
				TempDir = Path.Combine(Path.GetDirectoryName(destination)!, ".cinema-" + Guid.NewGuid().ToString("N"));
			}

			internal void Run(Process process)
			{
				using (process)
				{
					try
					{
						if (Cancel) return;
						Directory.CreateDirectory(TempDir);
						process.OutputDataReceived += (_, e) =>
						{
							if (e.Data != null) Line = e.Data;
						};
						process.ErrorDataReceived += (_, e) =>
						{
							if (!string.IsNullOrWhiteSpace(e.Data)) Error = e.Data;
						};
						if (!process.Start()) return;
						process.BeginOutputReadLine();
						process.BeginErrorReadLine();
						var timer = Stopwatch.StartNew();
						while (!process.WaitForExit(200))
						{
							if (!Cancel && timer.Elapsed.TotalMinutes < 5) continue;
							if (!Cancel) Error = "Download timed out";
							process.Kill();
							return;
						}
						process.WaitForExit();
						ExitCode = process.ExitCode;
					}
					catch (Exception e)
					{
						Error = e.Message;
						if (IsProcessRunning(process)) process.Kill();
					}
				}
			}

			internal void CleanUp()
			{
				try
				{
					if (!Directory.Exists(TempDir)) return;
					foreach (var file in Directory.GetFiles(TempDir)) File.Delete(file);
					Directory.Delete(TempDir);
				}
				catch (Exception e) { Log.Warn(e); }
			}
		}

		internal readonly List<Job> Jobs = new List<Job>();
		internal Job? Active { get; private set; }
		internal bool Paused;
		private bool _running;

		public void StartDownload(VideoConfig video, VideoQuality.Mode quality)
		{
			var path = video.VideoPath;
			if (string.IsNullOrEmpty(path) || video.LevelDir == null)
			{
				video.ErrorMessage = "Missing video folder";
				DownloadFinished?.Invoke(video);
				return;
			}

			var previous = Jobs.Find(j => string.Equals(j.Destination, path, StringComparison.OrdinalIgnoreCase));
			if (previous != null)
			{
				if (previous.Video.IsDownloading || previous == Active) return;
				Jobs.Remove(previous);
			}

			Jobs.Add(new Job(video, path!, quality));
			video.DownloadProgress = 0;
			video.ErrorMessage = null;
			video.DownloadState = DownloadState.Queued;
			Notify(video);
			if (!_running)
			{
				_running = true;
				CoroutineStarter.Instance.StartCoroutine(ProcessQueue());
			}
		}

		internal void Forget(VideoConfig video)
		{
			CancelDownload(video);
			Jobs.RemoveAll(j => j.Video == video);
		}

		public void CancelDownload(VideoConfig video)
		{
			var job = Jobs.Find(j => j.Video == video);
			if (job == null || !video.IsDownloading || job.Cancel) return;
			job.Cancel = true;
			if (job != Active) Finish(job);
			else Notify(video);
		}

		internal void Stop()
		{
			foreach (var job in Jobs.ToArray()) CancelDownload(job.Video);
		}

		private void Notify(VideoConfig video)
		{
			try { DownloadProgress?.Invoke(video); }
			catch (Exception e) { Log.Warn(e); }
		}

		private IEnumerator ProcessQueue()
		{
			yield return null;
			var delay = new WaitForSecondsRealtime(0.2f);
			try
			{
				while (true)
				{
					var next = Jobs.Find(j => j.Video.DownloadState == DownloadState.Queued);
					if (next == null) yield break;
					if (Paused || (PlaybackController.Instance && PlaybackController.Instance.InGameplay))
					{
						yield return delay;
						continue;
					}

					Active = next;
					var video = next.Video;
					video.DownloadState = DownloadState.Preparing;
					Notify(video);
					Task? task = null;
					try
					{
						if (File.Exists(next.Destination)) next.ExitCode = 0;
						else
						{
							var process = CreateDownloadProcess(video, next.Quality, next.Output);
							if (process != null) task = Task.Run(() => next.Run(process));
						}
					}
					catch (Exception e) { next.Error = e.Message; }

					string? lastLine = null;
					while (task != null && !task.IsCompleted)
					{
						yield return delay;
						var line = next.Line;
						if (line == null || lastLine == line || next.Cancel) continue;
						lastLine = line;
						var state = video.DownloadState;
						var progress = video.DownloadProgress;
						ParseDownloadProgress(video, line);
						if (state != video.DownloadState || progress != video.DownloadProgress) Notify(video);
					}

					if (task?.Exception != null) next.Error = task.Exception.GetBaseException().Message;
					Active = null;
					Finish(next);
					yield return null;
				}
			}
			finally { _running = false; }
		}

		private void Finish(Job job)
		{
			var video = job.Video;
			video.DownloadState = job.Cancel ? DownloadState.Cancelled : DownloadState.NotDownloaded;
			try
			{
				if (!job.Cancel && job.ExitCode == 0)
				{
					if (!File.Exists(job.Destination) && File.Exists(job.Output) && new FileInfo(job.Output).Length > 0)
						File.Move(job.Output, job.Destination);
					if (File.Exists(job.Destination) && new FileInfo(job.Destination).Length > 0)
					{
						video.DownloadProgress = 1;
						video.DownloadState = DownloadState.Downloaded;
					}
				}
			}
			catch (Exception e) { job.Error = e.Message; }
			if (video.DownloadState == DownloadState.NotDownloaded)
			{
				Log.Warn(job.Error ?? "Download did not produce a video");
				video.ErrorMessage = job.Error == null ? "Download failed" : ShortenErrorMessage(job.Error);
			}

			job.CleanUp();
			if (!Jobs.Contains(job)) return;
			try { DownloadFinished?.Invoke(video); }
			catch (Exception e) { Log.Warn(e); }
		}

		private static void ParseDownloadProgress(VideoConfig video, string line)
		{
			var match = DownloadProgressRegex.Match(line);
			if (!match.Success)
			{
				if (line.Contains("Converting video") || line.StartsWith("[Merger]") || line.StartsWith("[VideoConvertor]"))
				{
					video.DownloadState = DownloadState.Converting;
				}
				else if (line.Contains("[download]"))
				{
					if (line.EndsWith(".mp4"))
					{
						video.DownloadState = DownloadState.DownloadingVideo;
					}
					else if (line.EndsWith(".m4a"))
					{
						video.DownloadState = DownloadState.DownloadingAudio;
					}
					else
					{
						video.DownloadState = DownloadState.Downloading;
					}
				}

				return;
			}

			if (float.TryParse(match.Groups["percentage"].Value, NumberStyles.AllowDecimalPoint,
				CultureInfo.InvariantCulture, out var percent))
			{
				if (video.DownloadState == DownloadState.Preparing) video.DownloadState = DownloadState.Downloading;
				video.DownloadProgress = Math.Min(1f, percent / 100f);
			}
		}

		private Process? CreateDownloadProcess(VideoConfig video, VideoQuality.Mode quality, string output)
		{
			if (video.LevelDir == null || video.VideoPath == null)
			{
				Log.Error("LevelDir was null during download");
				return null;
			}

			string videoUrl;
			if (video.videoUrl != null)
			{
				if (UrlInWhitelist(video.videoUrl))
				{
					videoUrl = video.videoUrl;
				}
				else
				{
					Log.Error($"Video hoster for {video.videoUrl} is not allowed");
					return null;
				}
			}
			else if (video.videoID != null)
			{
				videoUrl = $"https://www.youtube.com/watch?v={video.videoID}";
			}
			else
			{
				Log.Error("Video config has neither videoID or videoUrl set");
				return null;
			}

			var videoFormat = VideoQuality.ToYoutubeDLFormat(video, quality);
			videoFormat = videoFormat.Length > 0 ? $" -f \"{videoFormat}\"" : "";

			if (videoUrl.IndexOfAny(new[] { '"', '\r', '\n' }) >= 0 || !Uri.TryCreate(videoUrl, UriKind.Absolute, out _)) return null;
			var downloadProcessArguments = $"\"{videoUrl}\" --newline --progress-delta 0.2" +
			                               videoFormat +
			                               " --no-cache-dir" + // Don't use temp storage
			                               $" -o \"{output.Replace("%", "%%")}\"" +
			                               " --no-playlist" + // Don't download playlists, only the first video
			                               " --no-part" + // Don't store download in parts, write directly to file
			                               " --recode-video mp4" + //Re-encode to mp4 (will be skipped most of the time, since it's already in an mp4 container)
			                               " --no-mtime" + //Video last modified will be when it was downloaded, not when it was uploaded to youtube
			                               " --socket-timeout 10"; //Retry if no response in 10 seconds Note: Not if download takes more than 10 seconds but if the time between any 2 messages from the server is 10 seconds

			return CreateProcess(downloadProcessArguments, video.LevelDir);
		}

		private bool UrlInWhitelist(string url)
		{
			return _videoHosterWhitelist.Any(url.StartsWith);
		}

		private static string ShortenErrorMessage(string rawError)
		{
			var error = rawError;
			error = Regex.Replace(error, @"^ERROR: ", "");
			var prefixRegex = new Regex(@"^\[(?<type>[^\]]*)\][^:]*:? (?<msg>.*)$");
			var match = prefixRegex.Match(error);
			string? errorType = null;
			if (match.Success)
			{
				error = match.Groups["msg"].Value;
				errorType = match.Groups["type"].Value;
				if (!string.IsNullOrEmpty(errorType))
				{
					errorType = errorType.FirstCharToUpper();
				}
			}

			if (error.Contains("The uploader has not made this video available in your country"))
			{
				error = "Video is geo-restricted";
			}
			else
			{
				error = $"{errorType ?? "Unknown"} error. See log for details.";
			}

			return error;
		}
	}
}