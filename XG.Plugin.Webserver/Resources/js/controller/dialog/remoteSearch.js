//
//  remoteSearch.js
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

define(['./module'], function (ng) {
	'use strict';

	ng.controller('RemoteSearchDialogCtrl', ['$scope', '$modalInstance', 'SignalrService',
		function ($scope, $modalInstance, SignalrService)
		{
			$scope.modes = ['Disabled', 'PrivateSearch', 'XdccSearch'];
			$scope.bots = [];
			$scope.servers = [];
			$scope.knownBots = [];
			$scope.error = null;

			var call = function (method, args, done)
			{
				SignalrService.call('remoteSearchHub', method, args, done, function ()
				{
					$scope.error = 'CallFailed';
				});
			};

			var clear = function ()
			{
				$scope.bot = { Guid: null, Server: null, Channel: null, Nick: '', Mode: 'Disabled' };
			};
			clear();

			$scope.load = function ()
			{
				call('load', [], function (data)
				{
					$scope.bots = data.Bots;
					// only once, new objects would clear the selected server
					if ($scope.servers.length == 0)
					{
						$scope.servers = data.Servers;
					}
				});
			};
			$scope.load();

			$scope.serverChanged = function ()
			{
				$scope.bot.Channel = null;
				$scope.knownBots = [];
			};

			$scope.channelChanged = function ()
			{
				$scope.knownBots = [];
				if ($scope.bot.Channel)
				{
					call('knownBots', [$scope.bot.Server.Name, $scope.bot.Channel], function (names)
					{
						$scope.knownBots = names;
					});
				}
			};

			var save = function (bot, done)
			{
				$scope.error = null;
				call('saveBot', [bot], function (error)
				{
					if (error == 'None')
					{
						done();
					}
					else
					{
						$scope.error = error;
					}
					// also after an error, to show what is really stored
					$scope.load();
				});
			};

			$scope.canAdd = function ()
			{
				return $scope.bot.Server && $scope.bot.Channel && $scope.bot.Nick;
			};

			$scope.add = function ()
			{
				if ($scope.canAdd())
				{
					save({ Guid: null, Server: $scope.bot.Server.Name, Channel: $scope.bot.Channel, Nick: $scope.bot.Nick, Mode: $scope.bot.Mode }, clear);
				}
			};

			$scope.change = function (bot)
			{
				save({ Guid: bot.Guid, Server: bot.Server, Channel: bot.Channel, Nick: bot.Nick, Mode: bot.Mode }, function () {});
			};

			$scope.remove = function (bot)
			{
				$scope.error = null;
				call('removeBot', [bot.Guid], $scope.load);
			};
		}
	]);
});
