//
//  PackListing.cs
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
using System.Text.RegularExpressions;
using System.Threading;
using XG.Extensions;

namespace XG.Plugin.Irc.Parser
{
	/// <summary>
	/// A line of a pack list: #123  42x [ 85M] Some.File.mkv. Only reads the text, does not know or change any packet.
	/// </summary>
	public class PackListing
	{
		static readonly string[] Regexes =
		{
			"#(?<pack_id>\\d+)(\u0240|)\\s+(\\d*)x\\s+\\[\\s*(?<pack_size>[\\<\\>\\d.]+)(?<pack_add>[BbGgiKMs]+)\\]\\s+(?<pack_name>.*)"
		};

		/// <summary>null if the number is too large for XG</summary>
		public int? Id { get; private set; }

		public string Name { get; private set; }

		/// <summary>The announced size in bytes, or null for a unit XG does not know.</summary>
		public Int64? Size { get; private set; }

		/// <summary>
		/// The announced pack, or null if the line is something else.
		/// </summary>
		public static PackListing Parse(string aText)
		{
			var match = Helper.Match(aText, Regexes);
			if (!match.Success)
			{
				return null;
			}
			int id;
			return new PackListing
			{
				Id = int.TryParse(match.Groups["pack_id"].ToString(), out id) ? id : (int?) null,
				Name = CleanName(match.Groups["pack_name"].ToString()),
				Size = ParseSize(match.Groups["pack_size"].ToString(), match.Groups["pack_add"].ToString())
			};
		}

		public static string CleanName(string aName)
		{
			string tData = Helper.RemoveSpecialIrcChars(aName);
			tData = tData.Replace("  ", " ");
			return tData.RemoveSpecialChars();
		}

		public static Int64? ParseSize(string aSize, string aUnit)
		{
			double sizeFormated;
			string stringSize = aSize.Replace("<", "").Replace(">", "");
			if (Thread.CurrentThread.CurrentCulture.NumberFormat.NumberDecimalSeparator == ",")
			{
				stringSize = stringSize.Replace('.', ',');
			}
			double.TryParse(stringSize, out sizeFormated);

			switch (aUnit.ToLower())
			{
				case "k":
				case "kb":
					return (Int64) (sizeFormated * 1024);

				case "m":
				case "mb":
					return (Int64) (sizeFormated * 1024 * 1024);

				case "g":
				case "gb":
					return (Int64) (sizeFormated * 1024 * 1024 * 1024);
			}
			return null;
		}
	}
}
