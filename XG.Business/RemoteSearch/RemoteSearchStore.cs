//
//  RemoteSearchStore.cs
//  This file is part of XG - XDCC Grabscher
//  http://www.larsformella.de/lang/en/portfolio/programme-software/xg
//
//  This program is free software; you can redistribute it and/or modify
//  it under the terms of the GNU General Public License as published by
//  the Free Software Foundation; either version 2 of the License, or
//  (at your option) any later version.
//
//  This program is distributed in the hope that it will be useful,
//  but WITHOUT ANY WARRANTY; without even the implied warranty of
//  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
//  GNU General Public License for more details.
//
//  You should have received a copy of the GNU General Public License
//  along with this program; if not, write to the Free Software
//  Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA 02111-1307 USA
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using log4net;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace XG.Business.RemoteSearch
{
	/// <summary>
	/// Keeps the configured bots in a small JSON file next to the XG database, so they survive the removal
	/// of offline bots and need no change of the database.
	/// </summary>
	public class RemoteSearchStore
	{
		static readonly ILog Log = LogManager.GetLogger(MethodBase.GetCurrentMethod().DeclaringType);

		class Content
		{
			public int Version { get; set; }

			public List<RemoteSearchBot> Bots { get; set; }
		}

		static readonly JsonSerializerSettings SerializerSettings = new JsonSerializerSettings
		{
			Formatting = Formatting.Indented,
			Converters = new List<JsonConverter> { new StringEnumConverter() }
		};

		readonly string _path;

		public RemoteSearchStore(string aPath)
		{
			_path = aPath;
		}

		public List<RemoteSearchBot> Load()
		{
			foreach (string path in new[] { _path, _path + ".bak" })
			{
				if (!File.Exists(path))
				{
					continue;
				}
				try
				{
					var content = JsonConvert.DeserializeObject<Content>(File.ReadAllText(path, Encoding.UTF8), SerializerSettings);
					if (content != null && content.Bots != null)
					{
						// the file can be edited by hand, a wrong entry is dropped instead of being searched
						content.Bots.RemoveAll(bot => bot == null || bot.Guid == Guid.Empty || string.IsNullOrWhiteSpace(bot.Server) ||
							string.IsNullOrWhiteSpace(bot.Channel) || !RemoteSearcher.IsValidNick(bot.Nick) || !Enum.IsDefined(typeof(RemoteSearchMode), bot.Mode));
						return content.Bots;
					}
				}
				catch (Exception ex)
				{
					Log.Error("Load() can not read " + path, ex);
				}
			}
			return new List<RemoteSearchBot>();
		}

		/// <summary>
		/// Writes a temporary file first and swaps it in, an interrupted write must not lose the bots.
		/// </summary>
		public void Save(IEnumerable<RemoteSearchBot> aBots)
		{
			string json = JsonConvert.SerializeObject(new Content { Version = 1, Bots = new List<RemoteSearchBot>(aBots) }, SerializerSettings);
			string tmpPath = _path + ".tmp";

			Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path)));
			byte[] bytes = new UTF8Encoding(false).GetBytes(json);
			using (var stream = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
			{
				stream.Write(bytes, 0, bytes.Length);
				stream.Flush(true);
			}

			if (File.Exists(_path))
			{
				File.Replace(tmpPath, _path, _path + ".bak");
			}
			else
			{
				File.Move(tmpPath, _path);
			}
		}
	}
}
