// Copyright (c) Files Community
// Licensed under the MIT License.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Files.Platform.MacOS
{
	/// <summary>
	/// Finder's tags: the favourite tags Finder lists in its sidebar (<c>FavoriteTagNames</c> in the
	/// <c>com.apple.finder</c> preferences) and the colour Finder gives a tag.
	/// </summary>
	/// <remarks>
	/// Finder keeps tag colours in iCloud, not in a local file. A tag's colour is read from a file that
	/// carries it (its <c>_kMDItemUserTags</c> entries are <c>name\ncolour</c>), found with Spotlight; the
	/// standard colour tags ("Red", "红色", ...) fall back to FinderKit's localized colour names.
	/// Reading colours spawns Spotlight queries: call <see cref="ReadColorCode"/> off the UI thread.
	/// </remarks>
	public static class MacOSFinderTags
	{
		private const string FinderDomain = "com.apple.finder";
		private const string FavoritesKey = "FavoriteTagNames";
		private const string MdfindPath = "/usr/bin/mdfind";
		private const string ColorNamesTable = "/System/Library/PrivateFrameworks/FinderKit.framework/Resources/LocalizableMerged.loctable";
		private const string ColorNameKeyPrefix = "TG_COLOR_";
		private const int MaxFilesChecked = 16;
		private static readonly TimeSpan MdfindTimeout = TimeSpan.FromSeconds(5);

		/// <summary>Finder's label colours, indexed by the colour code used in <c>_kMDItemUserTags</c>.</summary>
		private static readonly string?[] ColorsByCode =
		[
			null,      // 0: no colour
			"#8E8E93", // 1: Gray
			"#32D74B", // 2: Green
			"#BF5AF2", // 3: Purple
			"#0A84FF", // 4: Blue
			"#FFD60A", // 5: Yellow
			"#FF5257", // 6: Red
			"#FF9F0A", // 7: Orange
		];

		// The standard colour tag names in every language macOS ships, read once.
		private static readonly Lazy<IReadOnlyDictionary<string, int>> StandardColorCodes = new(ReadStandardColorCodes);

		// Colours chosen in the app, used when the app writes the tag onto a file.
		private static readonly ConcurrentDictionary<string, int> ChosenColorCodes = new(StringComparer.OrdinalIgnoreCase);

		/// <summary>Returns Finder's favourite tag names, in Finder's order, or an empty list.</summary>
		public static IReadOnlyList<string> ReadFavoriteNames()
			=> ReadFavorites()?.Where(static name => !string.IsNullOrWhiteSpace(name)).ToArray() ?? [];

		/// <summary>
		/// Replaces Finder's favourite tags with <paramref name="names"/>, keeping any blank entry Finder stores.
		/// Returns <see langword="false"/> when the preferences could not be written.
		/// </summary>
		public static bool WriteFavoriteNames(IReadOnlyList<string> names)
		{
			// An unreadable preference is left alone rather than replaced.
			if (ReadFavorites() is not { } current)
				return false;

			var updated = MergeFavorites(current, names);
			return updated.SequenceEqual(current, StringComparer.Ordinal) || WriteFavorites(updated);
		}

		/// <summary>
		/// Returns the Finder colour code (1-7) of a tag, or <see langword="null"/> when it has none. A colour
		/// found on a tagged file wins over the standard colour of a standard tag name.
		/// </summary>
		public static int? ReadColorCode(string name)
		{
			if (string.IsNullOrEmpty(name))
				return null;

			foreach (var path in FindTaggedFiles(name))
			{
				var value = MacOSXattr.Get(path, MacOSFileTagsStore.AttributeName);
				if (value is not null && ColorCodeFor(name, BinaryPlist.DecodeStrings(value)) is { } code)
					return code;
			}

			return StandardColorCode(name);
		}

		/// <summary>Returns the colour code of a standard colour tag name in any language, or <see langword="null"/>.</summary>
		public static int? StandardColorCode(string name)
			=> StandardColorCodes.Value.TryGetValue(name, out var code) ? code : null;

		/// <summary>Records the colour the app gives a tag, so writing it onto a file uses that colour.</summary>
		public static void SetChosenColor(string name, string hexColor)
		{
			if (NearestColorCode(hexColor) is { } code)
				ChosenColorCodes[name] = code;
			else
				ChosenColorCodes.TryRemove(name, out _);
		}

		/// <summary>Forgets the colour the app chose for a tag (renamed or deleted).</summary>
		public static void ClearChosenColor(string name)
			=> ChosenColorCodes.TryRemove(name, out _);

		/// <summary>Returns the colour the app chose for a tag, which replaces the colour a file carries.</summary>
		internal static int? ChosenColorCode(string name)
			=> ChosenColorCodes.TryGetValue(name, out var code) ? code : null;

		/// <summary>Returns the colour code to write for a tag the file does not carry yet, or <see langword="null"/>.</summary>
		internal static int? ColorCodeForNewTag(string name)
			=> ChosenColorCodes.TryGetValue(name, out var code) ? code : StandardColorCode(name);

		/// <summary>Maps a Finder colour code to <c>#RRGGBB</c>, or <see langword="null"/> for none or unknown.</summary>
		public static string? ColorHex(int code)
			=> code >= 0 && code < ColorsByCode.Length ? ColorsByCode[code] : null;

		/// <summary>Returns the Finder colour code closest to <paramref name="hexColor"/>, or <see langword="null"/> if it cannot be parsed.</summary>
		internal static int? NearestColorCode(string hexColor)
		{
			if (!TryParseHex(hexColor, out var r, out var g, out var b))
				return null;

			var best = 1;
			var bestDistance = long.MaxValue;
			for (var code = 1; code < ColorsByCode.Length; code++)
			{
				TryParseHex(ColorsByCode[code]!, out var cr, out var cg, out var cb);
				long distance = (r - cr) * (r - cr) + (g - cg) * (g - cg) + (b - cb) * (b - cb);
				if (distance < bestDistance)
				{
					best = code;
					bestDistance = distance;
				}
			}

			return best;
		}

		/// <summary>Returns the Finder colour code stored for <paramref name="name"/> in a file's tag entries.</summary>
		internal static int? ColorCodeFor(string name, IReadOnlyList<string> finderTags)
		{
			foreach (var tag in finderTags)
			{
				var separator = tag.IndexOf('\n');
				if (separator < 0 || !string.Equals(tag[..separator], name, StringComparison.OrdinalIgnoreCase))
					continue;

				return int.TryParse(tag.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var code) && code is > 0 and < 8
					? code
					: null;
			}

			return null;
		}

		/// <summary>
		/// Builds Finder's new favourites: <paramref name="names"/> in order, after any blank entries Finder keeps
		/// at the start of <paramref name="current"/>. Names are de-duplicated case-insensitively.
		/// </summary>
		internal static string[] MergeFavorites(IReadOnlyList<string> current, IReadOnlyList<string> names)
		{
			var result = current.TakeWhile(string.IsNullOrEmpty).ToList();
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var name in names)
			{
				if (!string.IsNullOrWhiteSpace(name) && seen.Add(name))
					result.Add(name);
			}
			return [.. result];
		}

		/// <summary>Maps each localized standard colour name (<c>TG_COLOR_1</c>..<c>TG_COLOR_7</c>) to its code.</summary>
		internal static Dictionary<string, int> BuildStandardColorCodes(IEnumerable<IReadOnlyDictionary<string, string>> localizations)
		{
			var codes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			foreach (var strings in localizations)
			{
				for (var code = 1; code < ColorsByCode.Length; code++)
				{
					if (strings.TryGetValue(ColorNameKeyPrefix + code.ToString(CultureInfo.InvariantCulture), out var name) && !string.IsNullOrWhiteSpace(name))
						codes.TryAdd(name, code);
				}
			}
			return codes;
		}

		/// <summary>Escapes a value for a double-quoted Spotlight query string, where <c>*</c> and <c>?</c> are wildcards.</summary>
		internal static string EscapeQueryValue(string value)
		{
			var builder = new StringBuilder(value.Length + 8);
			foreach (var c in value)
			{
				if (c is '\\' or '"' or '*' or '?')
					builder.Append('\\');
				builder.Append(c);
			}
			return builder.ToString();
		}

		private static bool TryParseHex(string hex, out int r, out int g, out int b)
		{
			r = g = b = 0;
			var span = hex.AsSpan().TrimStart('#');
			if (span.Length == 8)
				span = span[2..]; // #AARRGGBB
			if (span.Length != 6 || !int.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
				return false;

			r = (value >> 16) & 0xFF;
			g = (value >> 8) & 0xFF;
			b = value & 0xFF;
			return true;
		}

		private static List<string> FindTaggedFiles(string name)
		{
			var paths = new List<string>();
			var startInfo = new ProcessStartInfo(MdfindPath)
			{
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false,
				StandardOutputEncoding = Encoding.UTF8,
			};
			startInfo.ArgumentList.Add("-0");
			startInfo.ArgumentList.Add($"kMDItemUserTags == \"{EscapeQueryValue(name)}\"");

			try
			{
				using var process = Process.Start(startInfo);
				if (process is null)
					return paths;

				process.ErrorDataReceived += static (_, _) => { };
				process.BeginErrorReadLine();

				// Read() blocks while Spotlight is silent, so the time limit kills the process from a timer;
				// that closes its output and ends the loop.
				using var timeout = new Timer(static state => Stop((Process)state!), process, MdfindTimeout, Timeout.InfiniteTimeSpan);

				var reader = process.StandardOutput;
				var current = new StringBuilder();
				int c;
				while (paths.Count < MaxFilesChecked && (c = reader.Read()) >= 0)
				{
					if (c != '\0')
					{
						current.Append((char)c);
						continue;
					}

					if (current.Length > 0)
						paths.Add(current.ToString());
					current.Clear();
				}

				// Spotlight may list many more files than are needed: stop it rather than drain the output.
				Stop(process);
			}
			catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
			{
			}

			return paths;
		}

		private static void Stop(Process process)
		{
			try
			{
				if (!process.HasExited)
					process.Kill(entireProcessTree: true);
			}
			catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or Win32Exception or ObjectDisposedException) { }
		}

		private static IReadOnlyDictionary<string, int> ReadStandardColorCodes()
		{
			if (!MacOSObjC.IsAvailable || !File.Exists(ColorNamesTable))
				return new Dictionary<string, int>();

			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				// The table is a plist: { locale: { key: localized string } }.
				var table = MacOSObjC.Msg(MacOSObjC.Class("NSDictionary"), MacOSObjC.Sel("dictionaryWithContentsOfFile:"), MacOSObjC.NSString(ColorNamesTable));
				if (table == IntPtr.Zero)
					return new Dictionary<string, int>();

				var dictionaryClass = MacOSObjC.Class("NSDictionary");
				var stringClass = MacOSObjC.Class("NSString");
				var locales = MacOSObjC.Msg(table, MacOSObjC.Sel("allValues"));
				var count = (long)MacOSObjC.MsgUInt(locales, MacOSObjC.Sel("count"));
				var localizations = new List<IReadOnlyDictionary<string, string>>();
				for (long i = 0; i < count; i++)
				{
					var strings = MacOSObjC.Msg(locales, MacOSObjC.Sel("objectAtIndex:"), (IntPtr)i);
					if (strings == IntPtr.Zero || !MacOSObjC.MsgBool(strings, MacOSObjC.Sel("isKindOfClass:"), dictionaryClass, IntPtr.Zero))
						continue;

					var names = new Dictionary<string, string>(StringComparer.Ordinal);
					for (var code = 1; code < ColorsByCode.Length; code++)
					{
						var key = ColorNameKeyPrefix + code.ToString(CultureInfo.InvariantCulture);
						var value = MacOSObjC.Msg(strings, MacOSObjC.Sel("objectForKey:"), MacOSObjC.NSString(key));
						if (value != IntPtr.Zero && MacOSObjC.MsgBool(value, MacOSObjC.Sel("isKindOfClass:"), stringClass, IntPtr.Zero)
							&& MacOSObjC.ToManagedString(value) is { } name)
						{
							names[key] = name;
						}
					}
					localizations.Add(names);
				}

				return BuildStandardColorCodes(localizations);
			}
			catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
			{
				return new Dictionary<string, int>();
			}
			finally
			{
				MacOSObjC.AutoreleasePoolPop(pool);
			}
		}

		private static string[]? ReadFavorites()
		{
			if (!MacOSObjC.IsAvailable)
				return null;

			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				var defaults = OpenFinderDefaults();
				if (defaults == IntPtr.Zero)
					return null;

				try
				{
					var array = MacOSObjC.Msg(defaults, MacOSObjC.Sel("arrayForKey:"), MacOSObjC.NSString(FavoritesKey));
					if (array == IntPtr.Zero)
						return [];

					var stringClass = MacOSObjC.Class("NSString");
					var count = (long)MacOSObjC.MsgUInt(array, MacOSObjC.Sel("count"));
					var names = new List<string>((int)Math.Min(count, 256));
					for (long i = 0; i < count; i++)
					{
						var item = MacOSObjC.Msg(array, MacOSObjC.Sel("objectAtIndex:"), (IntPtr)i);
						if (item == IntPtr.Zero || !MacOSObjC.MsgBool(item, MacOSObjC.Sel("isKindOfClass:"), stringClass, IntPtr.Zero))
							return null; // An unexpected value: leave the preference alone.

						names.Add(MacOSObjC.ToManagedString(item) ?? string.Empty);
					}

					return [.. names];
				}
				finally
				{
					MacOSObjC.MsgVoid(defaults, MacOSObjC.Sel("release"));
				}
			}
			catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
			{
				return null;
			}
			finally
			{
				MacOSObjC.AutoreleasePoolPop(pool);
			}
		}

		private static bool WriteFavorites(IReadOnlyList<string> names)
		{
			if (!MacOSObjC.IsAvailable)
				return false;

			var pool = MacOSObjC.AutoreleasePoolPush();
			try
			{
				var defaults = OpenFinderDefaults();
				if (defaults == IntPtr.Zero)
					return false;

				try
				{
					var array = MacOSObjC.Msg(MacOSObjC.Class("NSMutableArray"), MacOSObjC.Sel("array"));
					if (array == IntPtr.Zero)
						return false;

					foreach (var name in names)
						MacOSObjC.MsgVoid(array, MacOSObjC.Sel("addObject:"), MacOSObjC.NSString(name));

					// Goes through cfprefsd, which tells Finder about the change.
					MacOSObjC.Msg(defaults, MacOSObjC.Sel("setObject:forKey:"), array, MacOSObjC.NSString(FavoritesKey));
					MacOSObjC.Msg(defaults, MacOSObjC.Sel("synchronize"));
					return true;
				}
				finally
				{
					MacOSObjC.MsgVoid(defaults, MacOSObjC.Sel("release"));
				}
			}
			catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
			{
				return false;
			}
			finally
			{
				MacOSObjC.AutoreleasePoolPop(pool);
			}
		}

		/// <summary>Returns a retained <c>NSUserDefaults</c> for Finder's domain; the caller releases it.</summary>
		private static IntPtr OpenFinderDefaults()
		{
			var instance = MacOSObjC.Msg(MacOSObjC.Class("NSUserDefaults"), MacOSObjC.Sel("alloc"));
			return instance == IntPtr.Zero
				? IntPtr.Zero
				: MacOSObjC.Msg(instance, MacOSObjC.Sel("initWithSuiteName:"), MacOSObjC.NSString(FinderDomain));
		}
	}
}
