//
//  SearchReplyParser.cs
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

using System.Text.RegularExpressions;
using XG.Business.RemoteSearch;

namespace XG.Plugin.Irc.Parser
{
	/// <summary>
	/// Understands the answers to private searches. Not one of the normal parsers: those see every line of
	/// everybody, these patterns only make sense for private lines of a bot that was asked.
	/// </summary>
	public static class SearchReplyParser
	{
		// iroffer: http://iroffer.net/doc/xdcc.7.html
		//    Searching for "words"...
		//     - Pack #123 matches, "Some.File.mkv"
		//    Search limit exceeded, please check the packlist for more results.
		//    Sorry, nothing was found, try a XDCC LIST
		//    Sorry, this command is unsupported
		static readonly Regex IrofferPack = Create("^\\W*Pack\\s+#(?<id>\\d+)\\s+matches\\s*,?\\s*[\"'](?<name>.*)[\"']\\W*$");
		static readonly Regex Header = Create("^\\W*(Searching for\\b|Search results?\\b|Results? for\\b|Suche nach\\b|Suchergebnisse?\\b)");
		static readonly Regex Limit = Create("^\\W*(Search limit exceeded|Too many (results|matches)|Suchlimit)");
		static readonly Regex Nothing = Create("^\\W*(Sorry, )?(nothing (was )?found|no (matching )?(results?|match(es)?|packs?|files?)( (was|were))?( found)?\\b|0 (results|matches|packs|files)\\b|nichts gefunden|keine (Treffer|Ergebnisse)\\b)");
		static readonly Regex Unsupported = Create("^\\W*(Sorry, )?(this command is unsupported|unknown command|command not found)");

		// a bot with its own script does not have to print the download count or the size: #123 [85M] name, #123: name
		static readonly Regex LoosePack = Create("^[\\s*|>-]*(Pack\\s*)?#(?<id>\\d+)\\s*[:|.)-]?\\s+(\\d+x\\s+)?([\\[(]\\s*(?<size>[<>]?\\d+(\\.\\d+)?)\\s*(?<unit>[KMG]i?B?)\\s*[\\])]\\s*[:|-]?\\s*)?(?<name>\\S.*)$");

		// formatting RemoveSpecialIrcChars leaves in: hex colors, italic, monospace, strikethrough
		static readonly Regex MoreFormatting = new Regex("\\x04([0-9a-fA-F]{6}(,[0-9a-fA-F]{6})?)?|[\\x11\\x1D\\x1E]", RegexOptions.Compiled);

		static Regex Create(string aPattern)
		{
			return new Regex(aPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
		}

		public static RemoteSearchReply Parse(string aText)
		{
			string text = Helper.RemoveSpecialIrcChars(MoreFormatting.Replace(aText ?? "", ""));
			var reply = new RemoteSearchReply { Kind = RemoteSearchReply.Kinds.Other, Text = text };

			var listing = PackListing.Parse(text);
			if (listing != null)
			{
				return Pack(reply, listing.Id, listing.Name, listing.Size);
			}

			var match = IrofferPack.Match(text);
			if (!match.Success)
			{
				match = LoosePack.Match(text);
			}
			if (match.Success)
			{
				int id;
				return Pack(reply, int.TryParse(match.Groups["id"].Value, out id) ? id : (int?) null, PackListing.CleanName(match.Groups["name"].Value),
					match.Groups["size"].Success ? PackListing.ParseSize(match.Groups["size"].Value, match.Groups["unit"].Value.Replace("i", "").Replace("I", "")) : null);
			}

			// the header repeats the words of the user, so it has to be recognized before anything else
			if (Header.IsMatch(text))
			{
				reply.Kind = RemoteSearchReply.Kinds.Header;
			}
			else if (Limit.IsMatch(text))
			{
				reply.Kind = RemoteSearchReply.Kinds.LimitReached;
			}
			else if (Nothing.IsMatch(text))
			{
				reply.Kind = RemoteSearchReply.Kinds.NothingFound;
			}
			else if (Unsupported.IsMatch(text))
			{
				reply.Kind = RemoteSearchReply.Kinds.Unsupported;
			}
			return reply;
		}

		static RemoteSearchReply Pack(RemoteSearchReply aReply, int? aId, string aName, long? aSize)
		{
			// pack numbers start with 1, a request for 0 would only confuse the bot
			if (aId.HasValue && aId.Value > 0 && aName != "")
			{
				aReply.Kind = RemoteSearchReply.Kinds.Pack;
				aReply.PackId = aId.Value;
				aReply.PackName = aName;
				aReply.PackSize = aSize ?? 0;
			}
			return aReply;
		}
	}
}
