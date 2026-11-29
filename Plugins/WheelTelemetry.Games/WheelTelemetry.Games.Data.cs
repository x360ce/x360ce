using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using x360ce.Plugins;

namespace x360ce.Plugins.Samples
{
	/// <summary>A game's rows in x360ce's telemetry data, which x360ce gives the plugin: the plugin keeps no list of games of its own.</summary>
	internal static class GameData
	{
		/// <summary>Stands for the page's port in a step and in a file the plugin installs.</summary>
		public const string PortText = "{Port}";

		/// <summary>The port a game sends to unless the person sets another: the Wheel Telemetry plugin's.</summary>
		public const int DefaultPort = 37150;

		/// <summary>The game whose program file this is, by its name; null for a file the data does not name.</summary>
		public static ITelemetryGame Find(IPluginTelemetryData data, string gamePath)
		{
			var name = Path.GetFileName(gamePath ?? "");
			return data == null ? null : data.Games.FirstOrDefault(x => x.IsEnabled && Is(x.FileName, name));
		}

		public static ITelemetryGameStep[] Warnings(IPluginTelemetryData data, ITelemetryGame game)
		{
			return data.GameSteps.Where(x => x.TelemetryGameId == game.TelemetryGameId && x.IsWarning).OrderBy(x => x.StepOrder).ToArray();
		}

		public static ITelemetryGameStep[] Steps(IPluginTelemetryData data, ITelemetryGame game)
		{
			return data.GameSteps.Where(x => x.TelemetryGameId == game.TelemetryGameId && !x.IsWarning).OrderBy(x => x.StepOrder).ToArray();
		}

		public static ITelemetryGameMod[] Mods(IPluginTelemetryData data, ITelemetryGame game)
		{
			return data.GameMods.Where(x => x.TelemetryGameId == game.TelemetryGameId).OrderBy(x => x.ModOrder).ToArray();
		}

		public static ITelemetryGameFile[] Files(IPluginTelemetryData data, ITelemetryGame game)
		{
			return data.GameFiles.Where(x => x.TelemetryGameId == game.TelemetryGameId).ToArray();
		}

		/// <summary>The telemetry the game sends; null when the data has no such format.</summary>
		public static ITelemetryFormat Format(IPluginTelemetryData data, ITelemetryGame game)
		{
			return data.Formats.FirstOrDefault(x => x.TelemetryFormatId == game.TelemetryFormatId);
		}

		/// <summary>The first official page of the format's specification; null when its publisher has none.</summary>
		public static ITelemetryFormatSpec Spec(IPluginTelemetryData data, ITelemetryGame game)
		{
			return data.FormatSpecs.Where(x => x.TelemetryFormatId == game.TelemetryFormatId && !string.IsNullOrEmpty(x.Url)).OrderBy(x => x.SpecOrder).FirstOrDefault();
		}

		/// <summary>Program files are compared as Windows compares file names: without regard to case.</summary>
		static bool Is(string a, string b)
		{
			return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>The text of a file the plugin carries in its Resources folder, or null when it carries none so named.</summary>
		public static string ResourceText(string name)
		{
			var assembly = typeof(GameData).Assembly;
			var full = assembly.GetManifestResourceNames().FirstOrDefault(x => x.EndsWith(".Resources." + name, StringComparison.Ordinal));
			if (full == null)
				return null;
			using (var stream = assembly.GetManifestResourceStream(full))
			using (var reader = new StreamReader(stream))
				return reader.ReadToEnd();
		}

		/// <summary>
		/// Whether a mod's files are in the game's folder (showing every file such as ScriptHookV.dll, xinput1_4.dll and
		/// args.txt, or any missing file), or there but not the one this game needs; else whether x360ce's copy holds it,
		/// with the release downloaded; else not downloaded.
		/// </summary>
		/// <param name="store">x360ce's copy of the game's mods, see <see cref="ModStore.Folder"/>; null when x360ce gave the plugin no folder.</param>
		public static string ModState(ITelemetryGameMod mod, string folder, string store)
		{
			var detectPath = Path.Combine(folder, mod.DetectFile);
			if (File.Exists(detectPath))
			{
				var product = (FileVersionInfo.GetVersionInfo(detectPath).ProductName ?? "").Trim();
				if (!string.IsNullOrEmpty(mod.DetectProduct) && product.IndexOf(mod.DetectProduct, StringComparison.OrdinalIgnoreCase) < 0)
					return product.Length == 0
						? string.Format(PluginText.T("WheelTelemetry.Games.ModWrongFile", "Installed: {0}, which is not {1}. This game needs {1}."), mod.DetectFile, mod.Name)
						: string.Format(PluginText.T("WheelTelemetry.Games.ModWrongProduct", "Installed: {0} of {1}, which is not {2}. This game needs {2}."), mod.DetectFile, product, mod.Name);
			}
			var expected = ExpectedModFiles(mod);
			var present = expected.Where(x => File.Exists(Path.Combine(folder, x))).ToArray();
			if (present.Length > 0)
			{
				var missing = expected.Where(x => !File.Exists(Path.Combine(folder, x))).ToArray();
				var shown = string.Join(", ", present.Select(x =>
					Is(x, mod.DetectFile) ? FileAndVersion(Path.Combine(folder, x), x) : x));
				if (missing.Length == 0)
					return string.Format(PluginText.T("WheelTelemetry.Games.ModInstalled", "Installed: {0}."), shown);
				return string.Format(PluginText.T("WheelTelemetry.Games.ModPartlyInstalled", "Partly installed: {0}. Missing: {1}."), shown, string.Join(", ", missing));
			}
			if (ModStore.Has(store, mod))
			{
				// A mod file Remove moved into the store, which no download recorded, is named by its file and version.
				var release = ModStore.Release(store, mod) ?? FileAndVersion(ModStore.StoredPath(store, mod.DetectFile), mod.DetectFile);
				return string.Format(PluginText.T("WheelTelemetry.Games.ModDownloaded", "Downloaded {0}. Press Install."), release);
			}
			return PluginText.T("WheelTelemetry.Games.ModNotDownloaded", "Not downloaded.");
		}

		/// <summary>The files a mod puts in the game's folder, with DetectFile first so its version leads the line.</summary>
		public static string[] ExpectedModFiles(ITelemetryGameMod mod)
		{
			var files = ModStore.Files(mod);
			if (files.Length == 0)
				return string.IsNullOrEmpty(mod.DetectFile) ? new string[0] : new[] { mod.DetectFile };
			if (string.IsNullOrEmpty(mod.DetectFile))
				return files;
			return new[] { mod.DetectFile }
				.Concat(files.Where(x => !Is(x, mod.DetectFile)))
				.ToArray();
		}

		/// <summary>A file's name and, when it has one, its version, such as ScriptHookV.dll 1.0.3889.0.</summary>
		static string FileAndVersion(string path, string name)
		{
			var version = (FileVersionInfo.GetVersionInfo(path).FileVersion ?? "").Trim();
			return version.Length == 0 ? name : name + " " + version;
		}

		/// <summary>
		/// A copy of a mod's row, for a thread other than the interface's: x360ce's rows are read on the interface thread, and
		/// a download runs on a thread of its own.
		/// </summary>
		public static ITelemetryGameMod Copy(ITelemetryGameMod mod)
		{
			return new ModCopy(mod);
		}

		sealed class ModCopy : ITelemetryGameMod
		{
			public ModCopy(ITelemetryGameMod mod)
			{
				TelemetryGameModId = mod.TelemetryGameModId;
				TelemetryGameId = mod.TelemetryGameId;
				ModOrder = mod.ModOrder;
				Name = mod.Name;
				DetectFile = mod.DetectFile;
				DetectProduct = mod.DetectProduct;
				Url = mod.Url;
				DownloadFile = mod.DownloadFile;
				InstallFiles = mod.InstallFiles;
			}

			public Guid TelemetryGameModId { get; private set; }
			public Guid TelemetryGameId { get; private set; }
			public int ModOrder { get; private set; }
			public string Name { get; private set; }
			public string DetectFile { get; private set; }
			public string DetectProduct { get; private set; }
			public string Url { get; private set; }
			public string DownloadFile { get; private set; }
			public string InstallFiles { get; private set; }
		}
	}

	/// <summary>
	/// x360ce's copy of a game's mods: the files of each mod's download that the game needs, kept in the plugin's own folder
	/// for one game folder. Install copies them into the game's folder, and Remove takes them out again, so x360ce never
	/// needs a new download and never deletes the only copy of a mod.
	/// </summary>
	/// <remarks>
	/// Beside a mod's files, &lt;mod name&gt;.txt records the release downloaded, the zip's address and its SHA-256. The
	/// folder is outside the game's folder, where neither the game nor Steam's Verify integrity of game files looks. Only
	/// file paths and copies of rows are used here, so it runs on any thread.
	/// </remarks>
	internal static class ModStore
	{
		/// <summary>The line of a mod's record that names the release downloaded: a GitHub tag, or the zip's name without .zip.</summary>
		const string ReleaseKey = "Release=";

		/// <summary>The store for a game's folder, in the plugin's own folder; null when x360ce gave the plugin none.</summary>
		public static string Folder(string dataFolder, string gameFolder)
		{
			if (string.IsNullOrEmpty(dataFolder) || string.IsNullOrEmpty(gameFolder))
				return null;
			// The folder's name, and a short number made from its whole path, so two copies of a game in two libraries are kept
			// apart and the paths stay short: Grand Theft Auto V Enhanced 1A2B3C4D.
			var full = Path.GetFullPath(gameFolder).TrimEnd('\\');
			byte[] hash;
			using (var md5 = MD5.Create())
				hash = md5.ComputeHash(Encoding.UTF8.GetBytes(full.ToUpperInvariant()));
			return Path.Combine(dataFolder, "Mods", Path.GetFileName(full) + " " + BitConverter.ToString(hash, 0, 4).Replace("-", ""));
		}

		/// <summary>The zip entries the game needs, from the mod's InstallFiles, such as bin/ScriptHookV.dll.</summary>
		public static string[] Entries(ITelemetryGameMod mod)
		{
			return (mod.InstallFiles ?? "").Split(';').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
		}

		/// <summary>The names the mod's files have in the store and in the game's folder: the entries' file names, such as ScriptHookV.dll.</summary>
		public static string[] Files(ITelemetryGameMod mod)
		{
			return Entries(mod).Select(x => Path.GetFileName(x.Replace('/', '\\'))).ToArray();
		}

		/// <summary>Where a file of that name is in the store; null when there is no store.</summary>
		public static string StoredPath(string store, string name)
		{
			return string.IsNullOrEmpty(store) ? null : Path.Combine(store, Path.GetFileName(name));
		}

		/// <summary>True when the store holds every file of the mod.</summary>
		public static bool Has(string store, ITelemetryGameMod mod)
		{
			if (string.IsNullOrEmpty(store))
				return false;
			var files = GameData.ExpectedModFiles(mod);
			return files.Length > 0 && files.All(x => File.Exists(StoredPath(store, x)));
		}

		/// <summary>The release downloaded into the store, such as v1.1.0.6; null when no download recorded one.</summary>
		public static string Release(string store, ITelemetryGameMod mod)
		{
			var path = RecordPath(store, mod);
			if (path == null || !File.Exists(path))
				return null;
			var line = File.ReadAllLines(path).FirstOrDefault(x => x.StartsWith(ReleaseKey, StringComparison.Ordinal));
			return line == null ? null : line.Substring(ReleaseKey.Length).Trim();
		}

		/// <summary>Writes the mod's record: the release, the zip's address and its SHA-256.</summary>
		public static void Record(string store, ITelemetryGameMod mod, string release, string address, string sha256)
		{
			// The release and the address come from the source: a line break in either would make a line of its own.
			var text = ReleaseKey + OneLine(release) + "\r\nUrl=" + OneLine(address) + "\r\nSHA256=" + sha256 + "\r\n";
			File.WriteAllText(RecordPath(store, mod), text, new UTF8Encoding(false));
		}

		/// <summary>The text with its control characters, line breaks among them, made spaces.</summary>
		static string OneLine(string text)
		{
			return new string((text ?? "").Select(x => char.IsControl(x) ? ' ' : x).ToArray());
		}

		/// <summary>&lt;mod name&gt;.txt in the store; null when there is no store.</summary>
		static string RecordPath(string store, ITelemetryGameMod mod)
		{
			if (string.IsNullOrEmpty(store))
				return null;
			var name = new string((mod.Name ?? "").Select(x => Path.GetInvalidFileNameChars().Contains(x) ? '_' : x).ToArray());
			return Path.Combine(store, name + ".txt");
		}
	}

	/// <summary>
	/// Downloads a mod's latest release from its official source, which its Url names, into x360ce's copy of the game's mods:
	/// a GitHub project's releases page through GitHub's API, or the publisher's page that links the zip.
	/// </summary>
	/// <remarks>
	/// The download is held in memory, checked against the SHA-256 the source publishes, when it publishes one, and only the
	/// files the game needs are written, only once all of them are found in the zip. The source's own words, such as an
	/// error from the internet or from GitHub, are shown only inside the plugin's sentence that names the mod.
	/// </remarks>
	internal static class ModDownloader
	{
		/// <summary>How long a request may take.</summary>
		public const int TimeoutMs = 60000;

		/// <summary>The most an answer may hold, so a source can never fill x360ce's memory: a mod's zip is a few megabytes.</summary>
		public const int MaxBytes = 64 * 1024 * 1024;

		/// <summary>What x360ce says it is in each request: GitHub's API answers no request without it, and it says nothing more.</summary>
		const string UserAgent = "x360ce";

		/// <summary>The prefix GitHub gives an asset's SHA-256 in its digest.</summary>
		const string DigestPrefix = "sha256:";

		/// <summary>A GitHub project's releases page, its owner and its name: https://github.com/{owner}/{repo}/releases.</summary>
		static readonly Regex GitHubReleases = new Regex(@"^https://github\.com/(?<owner>[^/]+)/(?<repo>[^/]+)/releases/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

		/// <summary>A link's address on a page, in double or single quotes.</summary>
		static readonly Regex Href = new Regex("href\\s*=\\s*(?:\"(?<url>[^\"]*)\"|'(?<url>[^']*)')", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

		/// <summary>Downloads the mod into the store, replacing the files kept there before.</summary>
		/// <returns>Null when downloaded, or why not, in the page's words. Runs on any thread, and throws for no failure of the source, the internet or the disk.</returns>
		public static string Download(ITelemetryGameMod mod, string store)
		{
			if (string.IsNullOrEmpty(store))
				return string.Format(PluginText.T("WheelTelemetry.Games.NoModsFolder", "Could not download {0}: x360ce gave the plugin no folder to keep the mods in."), mod.Name);
			Uri source;
			if (!Uri.TryCreate(mod.Url ?? "", UriKind.Absolute, out source) || source.Scheme != Uri.UriSchemeHttps)
				return string.Format(PluginText.T("WheelTelemetry.Games.NotHttps", "Could not download {0}: its source, {1}, is not an https address."), mod.Name, mod.Url);
			try
			{
				ModDownload download;
				var github = GitHubReleases.Match(source.AbsoluteUri);
				if (github.Success)
				{
					var api = "https://api.github.com/repos/" + github.Groups["owner"].Value + "/" + github.Groups["repo"].Value + "/releases/latest";
					download = ParseRelease(Encoding.UTF8.GetString(Get(api, null, "application/vnd.github+json")), mod.DownloadFile);
				}
				else
				{
					var page = source.AbsoluteUri;
					var link = FindLink(Encoding.UTF8.GetString(Get(page, null, "text/html")), page, mod.DownloadFile);
					// The publisher's server sends its page again, not the zip, to a request that does not come from its page.
					download = link == null ? null : new ModDownload { Release = ZipName(new Uri(link)), Url = link, Referer = page };
				}
				if (download == null)
					return string.Format(PluginText.T("WheelTelemetry.Games.NoDownloadFile", "Could not download {0}: its source offers no file named as {1}."), mod.Name, mod.DownloadFile);
				var zip = Get(download.Url, download.Referer, "application/octet-stream");
				if (download.Digest != null && !string.Equals(download.Digest, Sha256(zip), StringComparison.OrdinalIgnoreCase))
					return string.Format(PluginText.T("WheelTelemetry.Games.DigestMismatch", "Could not download {0}: the file is not the one its source published, as its SHA-256 shows. Nothing was written."), mod.Name);
				return Extract(zip, mod, store, download.Release, download.Url);
			}
			catch (Exception ex) when (ex is WebException || ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException || ex is ArgumentException)
			{
				// The internet's, GitHub's and Windows' own words, and a DownloadFile that is not a regular expression.
				return string.Format(PluginText.T("WheelTelemetry.Games.DownloadFailed", "Could not download {0}: {1}."), mod.Name, ex.Message.TrimEnd('.', ' '));
			}
		}

		/// <summary>The release GitHub's API names latest: its tag, and the first asset whose name matches the pattern; null when none does.</summary>
		/// <param name="json">The answer of https://api.github.com/repos/{owner}/{repo}/releases/latest.</param>
		/// <param name="pattern">The mod's DownloadFile: a regular expression for the zip's file name.</param>
		public static ModDownload ParseRelease(string json, string pattern)
		{
			GitHubRelease release;
			// JSON that is not a release throws a SerializationException or reads with no assets; the JSON null reads as null.
			using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json ?? "")))
				release = (GitHubRelease)new DataContractJsonSerializer(typeof(GitHubRelease)).ReadObject(stream);
			if (release == null)
				return null;
			var name = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
			var asset = (release.Assets ?? new GitHubAsset[0])
				.FirstOrDefault(x => x != null && !string.IsNullOrEmpty(x.Name) && name.IsMatch(x.Name) && WebAddress(x.Url) != null);
			if (asset == null)
				return null;
			var digest = asset.Digest ?? "";
			return new ModDownload
			{
				Release = string.IsNullOrEmpty(release.TagName) ? ZipName(WebAddress(asset.Url)) : release.TagName,
				Url = asset.Url,
				Digest = digest.StartsWith(DigestPrefix, StringComparison.OrdinalIgnoreCase) ? digest.Substring(DigestPrefix.Length) : null,
			};
		}

		/// <summary>The first link on a page whose file name matches the pattern, made absolute against the page; null when none does.</summary>
		/// <param name="html">The page.</param>
		/// <param name="pageUrl">The page's address, which a link such as /files/ScriptHookV_3889.0_1158.13.zip is relative to.</param>
		/// <param name="pattern">The mod's DownloadFile: a regular expression for the zip's file name.</param>
		public static string FindLink(string html, string pageUrl, string pattern)
		{
			var name = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
			var page = new Uri(pageUrl);
			foreach (Match match in Href.Matches(html ?? ""))
			{
				Uri link;
				// A link that is no address, or not a web one, such as javascript: or file:, is passed over.
				if (!Uri.TryCreate(page, WebUtility.HtmlDecode(match.Groups["url"].Value), out link) || WebAddress(link.AbsoluteUri) == null)
					continue;
				if (name.IsMatch(FileName(link)))
					return link.AbsoluteUri;
			}
			return null;
		}

		/// <summary>The address when it is an absolute http or https one, which the download may request; null for anything else a source sends.</summary>
		static Uri WebAddress(string address)
		{
			Uri uri;
			return Uri.TryCreate(address ?? "", UriKind.Absolute, out uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri : null;
		}

		/// <summary>Writes the files the mod's InstallFiles names from its zip into the store, each by its file name, then the mod's record.</summary>
		/// <param name="zip">The zip, as downloaded.</param>
		/// <param name="release">The release, recorded beside the files: a GitHub tag, or the zip's name without .zip.</param>
		/// <param name="address">The zip's address, recorded beside the files.</param>
		/// <returns>Null when written, or why not: nothing is written unless every file is found in the zip.</returns>
		public static string Extract(byte[] zip, ITelemetryGameMod mod, string store, string release, string address)
		{
			var entries = ModStore.Entries(mod);
			try
			{
				using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
				{
					// A zip made on Windows can separate folders with \, one made elsewhere with /.
					var found = entries.Select(x => archive.Entries.FirstOrDefault(e => string.Equals(Entry(e.FullName), Entry(x), StringComparison.OrdinalIgnoreCase))).ToArray();
					var missing = entries.Where((x, i) => found[i] == null).ToArray();
					if (missing.Length > 0)
						return string.Format(PluginText.T("WheelTelemetry.Games.NotInZip", "Could not download {0}: the zip holds no {1}. Nothing was written."), mod.Name, string.Join(", ", missing));
					Directory.CreateDirectory(store);
					for (var i = 0; i < entries.Length; i++)
					{
						using (var source = found[i].Open())
						using (var target = File.Create(ModStore.StoredPath(store, entries[i].Replace('/', '\\'))))
							source.CopyTo(target);
					}
				}
			}
			catch (InvalidDataException)
			{
				return string.Format(PluginText.T("WheelTelemetry.Games.NotAZip", "Could not download {0}: the file its source sent is not a zip. Nothing was written."), mod.Name);
			}
			ModStore.Record(store, mod, release, address, Sha256(zip));
			return null;
		}

		/// <summary>An entry's path with / between folders and none in front, as it is compared.</summary>
		static string Entry(string path)
		{
			return path.Replace('\\', '/').TrimStart('/');
		}

		/// <summary>The SHA-256 of the bytes, in lower-case hexadecimal, as GitHub publishes it.</summary>
		public static string Sha256(byte[] bytes)
		{
			using (var sha = SHA256.Create())
				return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
		}

		/// <summary>The last part of an address's path, such as ScriptHookV_3889.0_1158.13.zip.</summary>
		static string FileName(Uri address)
		{
			var segments = address.Segments;
			return segments.Length == 0 ? "" : Uri.UnescapeDataString(segments[segments.Length - 1]);
		}

		/// <summary>A zip's file name without .zip, such as ScriptHookV_3889.0_1158.13: the release of a page's download.</summary>
		static string ZipName(Uri address)
		{
			var name = FileName(address);
			return name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
		}

		/// <summary>Gets an address whole into memory, over TLS 1.2, following redirects, as GitHub's downloads need.</summary>
		/// <param name="referer">The page the request comes from, or null.</param>
		/// <param name="accept">What the answer may be.</param>
		/// <remarks>An error status arrives as a <see cref="WebException"/>.</remarks>
		public static byte[] Get(string address, string referer, string accept)
		{
			// Windows 7 and 8.1 do not offer TLS 1.2 to .NET Framework unless asked, and GitHub accepts nothing older.
			ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
			var request = (HttpWebRequest)WebRequest.Create(address);
			request.Method = "GET";
			request.UserAgent = UserAgent;
			request.Accept = accept;
			request.AllowAutoRedirect = true;
			request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
			request.Timeout = TimeoutMs;
			request.ReadWriteTimeout = TimeoutMs;
			if (referer != null)
				request.Referer = referer;
			using (var response = (HttpWebResponse)request.GetResponse())
			using (var stream = response.GetResponseStream())
			using (var memory = new MemoryStream())
			{
				var buffer = new byte[81920];
				int read;
				while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
				{
					memory.Write(buffer, 0, read);
					if (memory.Length > MaxBytes)
						throw new WebException(string.Format(CultureInfo.InvariantCulture, "{0} sent more than {1} MB", request.RequestUri.Host, MaxBytes / 1024 / 1024),
							WebExceptionStatus.MessageLengthLimitExceeded);
				}
				return memory.ToArray();
			}
		}

		/// <summary>The part of GitHub's latest release that a download reads.</summary>
		[DataContract]
		sealed class GitHubRelease
		{
			[DataMember(Name = "tag_name")]
			public string TagName = null;

			[DataMember(Name = "assets")]
			public GitHubAsset[] Assets = null;
		}

		/// <summary>A file of a GitHub release.</summary>
		[DataContract]
		sealed class GitHubAsset
		{
			[DataMember(Name = "name")]
			public string Name = null;

			[DataMember(Name = "browser_download_url")]
			public string Url = null;

			/// <summary>Such as sha256:f10da881..., or null for a file uploaded before GitHub published digests.</summary>
			[DataMember(Name = "digest")]
			public string Digest = null;
		}
	}

	/// <summary>The zip a source offers for a mod: its release, its address, and the SHA-256 the source publishes for it.</summary>
	internal sealed class ModDownload
	{
		/// <summary>A GitHub tag, such as v1.1.0.6, or the zip's name without .zip.</summary>
		public string Release;

		public string Url;

		/// <summary>The page the zip is linked from, sent as the request's Referer; null for a GitHub download.</summary>
		public string Referer;

		/// <summary>The SHA-256 in lower-case hexadecimal; null when the source publishes none.</summary>
		public string Digest;
	}

	/// <summary>
	/// Installs and removes a game's files, touching nothing else: the files its rows name, and x360ce's copy of its mods.
	/// Nothing moves unless the person presses Install or Remove.
	/// </summary>
	internal static class GameInstaller
	{
		/// <summary>Where a file goes; null for a path that leaves the game's folder.</summary>
		public static string FullPath(string folder, ITelemetryGameFile file)
		{
			if (string.IsNullOrEmpty(file.TargetPath) || Path.IsPathRooted(file.TargetPath))
				return null;
			var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
			var full = Path.GetFullPath(Path.Combine(root, file.TargetPath));
			return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full : null;
		}

		/// <summary>True for the game's own program file, there where the Games tab says it is.</summary>
		public static bool IsGame(ITelemetryGame game, string gamePath)
		{
			return game != null && File.Exists(gamePath) && string.Equals(game.FileName, Path.GetFileName(gamePath), StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>The first mod that neither x360ce's copy holds nor the game's folder has, which Install refuses; null when there is none.</summary>
		public static ITelemetryGameMod Missing(ITelemetryGameMod[] mods, string folder, string store)
		{
			return mods.FirstOrDefault(x => !ModStore.Has(store, x) && !File.Exists(Path.Combine(folder, x.DetectFile)));
		}

		/// <summary>How many of the mods' files are in the game's folder.</summary>
		public static int ModFiles(ITelemetryGameMod[] mods, string folder)
		{
			return mods.SelectMany(ModStore.Files).Count(x => File.Exists(Path.Combine(folder, x)));
		}

		/// <summary>
		/// Copies x360ce's copy of every mod into the game's folder, replacing what is there, then writes the game's files, the
		/// port put in where a file asks for it.
		/// </summary>
		/// <param name="store">x360ce's copy of the game's mods, see <see cref="ModStore.Folder"/>; null when x360ce gave the plugin no folder.</param>
		/// <returns>Null when installed, or why the game was refused. Windows' refusals, such as a folder that needs administrator rights, are thrown.</returns>
		public static string Install(IPluginTelemetryData data, ITelemetryGame game, string gamePath, int port, string store)
		{
			var refused = Check(data, game, gamePath);
			if (refused != null)
				return refused;
			var folder = Path.GetDirectoryName(gamePath);
			var mods = GameData.Mods(data, game);
			var missing = Missing(mods, folder, store);
			if (missing != null)
				return string.Format(PluginText.T("WheelTelemetry.Games.PressDownload", "Press Download first: {0} is not downloaded."), missing.Name);
			foreach (var name in mods.SelectMany(ModStore.Files))
			{
				var stored = ModStore.StoredPath(store, name);
				if (stored != null && File.Exists(stored))
					File.Copy(stored, Path.Combine(folder, name), true);
			}
			Write(data, game, folder, port);
			return null;
		}

		/// <summary>Writes the game's files again with another port, and nothing else.</summary>
		/// <returns>Null when written, or why the game was refused. Windows' refusals are thrown.</returns>
		public static string WritePort(IPluginTelemetryData data, ITelemetryGame game, string gamePath, int port)
		{
			var refused = Check(data, game, gamePath);
			if (refused != null)
				return refused;
			Write(data, game, Path.GetDirectoryName(gamePath), port);
			return null;
		}

		/// <summary>Why the game's files cannot be written, or null when they can: every file is checked before any is written, so a refusal writes nothing.</summary>
		static string Check(IPluginTelemetryData data, ITelemetryGame game, string gamePath)
		{
			if (!IsGame(game, gamePath))
				return "No " + (game == null ? "game x360ce knows" : game.FileName) + " at " + gamePath + ".";
			var folder = Path.GetDirectoryName(gamePath);
			foreach (var file in GameData.Files(data, game))
			{
				if (FullPath(folder, file) == null)
					return file.TargetPath + " is not in the game’s folder.";
				if (GameData.ResourceText(file.ResourceName) == null)
					return "The plugin does not carry " + file.ResourceName + ".";
			}
			return null;
		}

		/// <summary>Writes the game's files into its folder, the port put in where a file asks for it.</summary>
		static void Write(IPluginTelemetryData data, ITelemetryGame game, string folder, int port)
		{
			foreach (var file in GameData.Files(data, game))
			{
				var path = FullPath(folder, file);
				Directory.CreateDirectory(Path.GetDirectoryName(path));
				var text = GameData.ResourceText(file.ResourceName).Replace(GameData.PortText, port.ToString(CultureInfo.InvariantCulture));
				File.WriteAllText(path, text, new UTF8Encoding(false));
			}
		}

		/// <summary>
		/// Deletes the game's files from its folder, and the mods' files where x360ce's copy holds a file of that name; a mod
		/// file it has none of, such as one the person unzipped there, moves into its copy instead. Nothing else is touched.
		/// </summary>
		/// <param name="store">x360ce's copy of the game's mods; null when x360ce gave the plugin no folder, and then the mods' files stay.</param>
		/// <returns>Null when removed or not there, or why the game was refused. Windows' refusals, such as of a file the game holds open, are thrown.</returns>
		public static string Remove(IPluginTelemetryData data, ITelemetryGame game, string gamePath, string store)
		{
			if (!IsGame(game, gamePath))
				return "No " + (game == null ? "game x360ce knows" : game.FileName) + " at " + gamePath + ".";
			var folder = Path.GetDirectoryName(gamePath);
			foreach (var file in GameData.Files(data, game))
			{
				var path = FullPath(folder, file);
				if (path != null && File.Exists(path))
					File.Delete(path);
			}
			if (string.IsNullOrEmpty(store))
				return null;
			foreach (var name in GameData.Mods(data, game).SelectMany(ModStore.Files))
			{
				var path = Path.Combine(folder, name);
				if (!File.Exists(path))
					continue;
				var stored = ModStore.StoredPath(store, name);
				if (File.Exists(stored))
					File.Delete(path);
				else
				{
					Directory.CreateDirectory(store);
					File.Move(path, stored);
				}
			}
			return null;
		}

		/// <summary>How many of the game's files are in its folder.</summary>
		public static int Installed(IPluginTelemetryData data, ITelemetryGame game, string folder)
		{
			return GameData.Files(data, game).Count(x =>
			{
				var path = FullPath(folder, x);
				return path != null && File.Exists(path);
			});
		}

		/// <summary>The port the installed files send to: the number where a file the plugin carries has the port; the default when none says.</summary>
		public static int ReadPort(IPluginTelemetryData data, ITelemetryGame game, string folder)
		{
			foreach (var file in GameData.Files(data, game))
			{
				var path = FullPath(folder, file);
				var template = GameData.ResourceText(file.ResourceName);
				if (path == null || template == null || !File.Exists(path))
					continue;
				// The text before the port on its line, such as "Port=", finds the line in the installed file.
				var line = template.Replace("\r", "").Split('\n').FirstOrDefault(x => x.Contains(GameData.PortText));
				if (line == null)
					continue;
				var before = line.Substring(0, line.IndexOf(GameData.PortText, StringComparison.Ordinal));
				foreach (var installed in File.ReadAllLines(path))
				{
					int port;
					if (before.Length > 0 && installed.StartsWith(before, StringComparison.Ordinal)
						&& int.TryParse(installed.Substring(before.Length).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port))
						return port;
				}
			}
			return GameData.DefaultPort;
		}
	}

	/// <summary>
	/// Builds and runs a game's custom launch button from its catalogue row, such as starting PlayGTAV.exe with -nobattleye
	/// from the same folder as GTA5_Enhanced.exe or GTA5.exe.
	/// </summary>
	internal static class GameLauncher
	{
		/// <summary>The built-in English label for GTA V's BattlEye-free story-mode launch, matched so x360ce translates it.</summary>
		public const string StoryModeLabel = "Play Story Mode (no BattlEye)";

		/// <summary>True when the game's catalogue row declares a custom launch file or launch arguments.</summary>
		public static bool HasCustomLaunch(ITelemetryGame game)
		{
			return game != null
				&& (!string.IsNullOrWhiteSpace(game.LaunchFileName) || !string.IsNullOrWhiteSpace(game.LaunchArguments));
		}

		/// <summary>The English button name for accessibility and screen readers.</summary>
		public static string EnglishLabel(ITelemetryGame game)
		{
			var raw = (game == null ? "" : (game.LaunchLabel ?? "")).Trim();
			if (raw.Length > 0)
				return raw;
			var args = (game == null ? "" : (game.LaunchArguments ?? "")).Trim();
			return args.Length > 0 ? "Play (" + args + ")" : "Play";
		}

		/// <summary>The custom launch button for the game at <paramref name="gamePath"/>, or null when the game needs none.</summary>
		public static PluginGameLaunch GetLaunch(IPluginTelemetryData data, string gamePath)
		{
			return GetLaunch(GameData.Find(data, gamePath), gamePath);
		}

		/// <summary>The custom launch button for <paramref name="game"/> at <paramref name="gamePath"/>, or null when it needs none.</summary>
		public static PluginGameLaunch GetLaunch(ITelemetryGame game, string gamePath)
		{
			if (!HasCustomLaunch(game))
				return null;
			var folder = string.IsNullOrEmpty(gamePath) ? "" : (Path.GetDirectoryName(gamePath) ?? "");
			var targetName = string.IsNullOrWhiteSpace(game.LaunchFileName)
				? Path.GetFileName(gamePath ?? "")
				: Path.GetFileName(game.LaunchFileName.Trim());
			var targetPath = string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(targetName)
				? ""
				: Path.Combine(folder, targetName);
			var args = (game.LaunchArguments ?? "").Trim();
			var label = Label(game, args);
			var accessibleName = EnglishLabel(game);
			var exists = !string.IsNullOrEmpty(targetPath) && File.Exists(targetPath);
			string description;
			if (!exists)
			{
				description = string.IsNullOrEmpty(folder)
					? string.Format(PluginText.T("WheelTelemetry.Games.LaunchFolderMissing", "Set the game’s path first to start {0}."), targetName)
					: string.Format(PluginText.T("WheelTelemetry.Games.LaunchFileMissing", "{0} was not found in {1}."), targetName, folder);
			}
			else if (args.Length > 0)
			{
				description = string.Format(PluginText.T("WheelTelemetry.Games.LaunchWithArgs", "Starts {0} with {1} in the game’s folder."), targetName, args);
			}
			else
			{
				description = string.Format(PluginText.T("WheelTelemetry.Games.LaunchFile", "Starts {0} in the game’s folder."), targetName);
			}
			return new PluginGameLaunch
			{
				Label = label,
				AccessibleName = accessibleName,
				Description = description,
				FilePath = targetPath,
				Arguments = args,
				WorkingDirectory = folder,
				Enabled = exists,
			};
		}

		/// <summary>Starts the program described by <paramref name="launch"/>; returns null on success or why it could not start.</summary>
		public static string Start(PluginGameLaunch launch)
		{
			if (launch == null || string.IsNullOrEmpty(launch.FilePath) || !File.Exists(launch.FilePath))
				return launch == null
					? PluginText.T("WheelTelemetry.Games.LaunchUnavailable", "Custom launch is not available for this game.")
					: launch.Description;
			var info = new ProcessStartInfo(launch.FilePath, launch.Arguments ?? "")
			{
				WorkingDirectory = string.IsNullOrEmpty(launch.WorkingDirectory)
					? Path.GetDirectoryName(launch.FilePath)
					: launch.WorkingDirectory,
				UseShellExecute = true,
			};
			Process.Start(info);
			return null;
		}

		static string Label(ITelemetryGame game, string args)
		{
			var raw = (game.LaunchLabel ?? "").Trim();
			if (string.Equals(raw, StoryModeLabel, StringComparison.OrdinalIgnoreCase))
				return PluginText.T("WheelTelemetry.Games.PlayStoryMode", StoryModeLabel);
			if (raw.Length > 0)
				return raw;
			return args.Length > 0
				? string.Format(PluginText.T("WheelTelemetry.Games.PlayWithArgs", "Play ({0})"), args)
				: PluginText.T("WheelTelemetry.Games.Play", "Play");
		}
	}
}
