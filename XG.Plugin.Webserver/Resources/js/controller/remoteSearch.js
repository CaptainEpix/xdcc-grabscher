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

	ng.controller('RemoteSearchCtrl', ['$rootScope', '$scope', '$timeout', 'SignalrService',
		function ($rootScope, $scope, $timeout, SignalrService)
		{
			$scope.active = false;
			$scope.loaded = false;
			$scope.bots = [];
			$scope.sessions = [];
			$scope.session = null;
			$scope.form = { bot: null, term: '' };
			$scope.sort = { by: 'Id', reverse: false };
			// why the last search or download was not possible: { Error, Seconds }
			$scope.refused = null;
			$scope.fromMemory = false;
			// the same for single results, by guid: { Error, KnownName }
			$scope.notes = {};

			var timer = null;
			var sending = false;

			var call = function (method, args, done)
			{
				SignalrService.call('remoteSearchHub', method, args, done, function ()
				{
					sending = false;
					$scope.refused = { Error: 'CallFailed' };
				});
			};

			$scope.load = function ()
			{
				call('load', [], function (data)
				{
					$scope.loaded = true;
					$scope.sessions = data.Sessions;
					$scope.bots = $.grep(data.Bots, function (bot) { return bot.Mode != 'Disabled'; });

					var old = $scope.form.bot;
					$scope.form.bot = $scope.bots.length > 0 ? $scope.bots[0] : null;
					$.each($scope.bots, function (index, bot)
					{
						if (old != null && old.Guid == bot.Guid)
						{
							$scope.form.bot = bot;
						}
					});
				});
			};

			// this only asks XG for the results it has, the bot is not asked again
			var refresh = function (guid)
			{
				$timeout.cancel(timer);
				if (!$scope.active || guid == null)
				{
					return;
				}
				timer = $timeout(function () { refresh(guid); }, 5000);
				call('session', [guid], function (session)
				{
					if ($scope.selected != guid)
					{
						return;
					}
					var wasActive = $scope.session != null && $scope.session.Guid == guid && $scope.session.Active;
					$scope.session = session;
					if (session == null)
					{
						$scope.selected = null;
						$timeout.cancel(timer);
						$scope.load();
					}
					else if (session.Active)
					{
						$timeout.cancel(timer);
						timer = $timeout(function () { refresh(guid); }, 1000);
					}
					else if (wasActive)
					{
						if ($scope.refused != null && $scope.refused.Error == 'SearchRunning')
						{
							$scope.refused = null;
						}
						$scope.load();
					}
				});
			};

			$scope.selected = null;
			$scope.select = function (guid)
			{
				$scope.selected = guid;
				$scope.session = null;
				$scope.notes = {};
				refresh(guid);
			};

			$scope.command = function ()
			{
				var bot = $scope.form.bot;
				return bot == null ? '' : '/msg ' + bot.Nick + ' ' + (bot.Mode == 'XdccSearch' ? 'XDCC SEARCH' : '!search') + ' ' + ($scope.form.term || '…');
			};

			$scope.send = function ()
			{
				if (sending || $scope.form.bot == null)
				{
					return;
				}
				sending = true;
				$scope.refused = null;
				$scope.fromMemory = false;
				call('search', [$scope.form.bot.Guid, $scope.form.term || ''], function (answer)
				{
					sending = false;
					if (answer.Error != 'None')
					{
						$scope.refused = answer;
						return;
					}
					$scope.fromMemory = answer.FromMemory;
					$scope.select(answer.Session);
					$scope.load();
				});
			};

			$scope.cancel = function ()
			{
				var guid = $scope.selected;
				call('cancel', [guid], function () { refresh(guid); });
			};

			$scope.download = function (result, replaceKnown)
			{
				var guid = $scope.selected;
				delete $scope.notes[result.Guid];
				call('download', [guid, result.Guid, replaceKnown], function (answer)
				{
					if (answer.Error != 'None')
					{
						$scope.notes[result.Guid] = answer;
					}
					refresh(guid);
				});
			};

			$scope.sortBy = function (name)
			{
				$scope.sort.reverse = $scope.sort.by == name && !$scope.sort.reverse;
				$scope.sort.by = name;
			};

			$scope.sortIcon = function (name)
			{
				return $scope.sort.by != name ? '' : 'glyphicon glyphicon-sort-by-alphabet' + ($scope.sort.reverse ? '-alt' : '');
			};

			$rootScope.$on('OnSlideTo', function (e, slide)
			{
				$scope.active = slide == 6;
				if ($scope.active)
				{
					$scope.load();
					refresh($scope.selected);
				}
				else
				{
					$timeout.cancel(timer);
				}
			});

			$rootScope.$on('OnRemoteSearchBotsChanged', function ()
			{
				$scope.load();
			});
		}
	]);
});
