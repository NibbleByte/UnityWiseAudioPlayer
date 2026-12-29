using System;
using System.Collections.Generic;
using UnityEngine;

namespace DevLocker.Audio
{
	/// <summary>
	/// Enforces the playback limits of <see cref="AudioLimitGroup"/> and <see cref="Playback.LimitInstancesInterrupter"/>.
	///
	/// All sounds under the same limit are kept in a list, sorted by importance. The first MaxInstances of them are heard.
	/// Those pushed further back are stopped, or muted if they repeat. This means that everything past the limit is a muted repeating sound,
	/// waiting to move up when a more important one stops.
	///
	/// A sound can have both limits. If it is muted by its asset limit, it stays out of the group, so it doesn't take a slot there.
	/// </summary>
	internal static class AudioLimiter
	{
		/// <summary>
		/// What identifies a limit: the limited conductor asset or group, together with the player it applies to.
		/// </summary>
		internal readonly struct LimitPlayerBind : IEquatable<LimitPlayerBind>
		{
			public readonly UnityEngine.Object Limit;
			public readonly AudioPlayer Player;		// Null if the limit is global.

			public LimitPlayerBind(UnityEngine.Object limit, AudioPlayer player)
			{
				Limit = limit;
				Player = player;
			}

			// By reference, so it still works if any of them got destroyed.
			public bool Equals(LimitPlayerBind other) => ReferenceEquals(Limit, other.Limit) && ReferenceEquals(Player, other.Player);
			public override bool Equals(object obj) => obj is LimitPlayerBind other && Equals(other);
			public override int GetHashCode() => HashCode.Combine(Limit, Player);
		}

		/// <summary>
		/// Sounds sharing the same limit.
		/// </summary>
		internal class LimitList
		{
			public LimitPlayerBind Key;

			public int MaxInstances;
			public bool DropNewest;
			public AudioPlaybackSettings.FadeSettings FadeOut;	// Repeating sounds also use it to fade back in.

			public readonly List<AudioPlayback> Playbacks = new List<AudioPlayback>();	// Most important first.
		}

		// Lists are removed when empty.
#if UNITY_6000_7_OR_NEWER
		[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
		private static readonly Dictionary<LimitPlayerBind, LimitList> s_AssetLimits = new Dictionary<LimitPlayerBind, LimitList>();
#if UNITY_6000_7_OR_NEWER
		[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
		private static readonly Dictionary<LimitPlayerBind, LimitList> s_GroupLimits = new Dictionary<LimitPlayerBind, LimitList>();

#if UNITY_6000_7_OR_NEWER
		[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
		private static long s_LastStartOrder;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ClearStaticsCache()
		{
			s_AssetLimits.Clear();
			s_GroupLimits.Clear();
			s_LastStartOrder = 0;
		}

		/// <summary>
		/// Add the new playback to its limits, pushing out a less important one if needed.
		/// If the new one is the least important, it starts muted if it repeats. Otherwise returns false and it should be dropped.
		/// </summary>
		public static bool TryEnter(AudioPlayback playback)
		{
			if (playback.AssetLimit == null && playback.LimitGroup == null)
				return true;

			playback.LimitStartOrder = ++s_LastStartOrder;

			if (EnterAssetLimit(playback) && EnterGroupLimit(playback))
				return true;

			if (playback.Repeat.IsRepeating) {
				// No event, it is just starting.
				playback.SetMutedByLimit(true, default);
				return true;
			}

			Leave(playback);
			return false;
		}

		/// <summary>
		/// Remove the playback from its limits, so the next muted ones can be heard.
		/// Call as soon as it starts stopping. Does nothing if it already left.
		/// </summary>
		public static void Leave(AudioPlayback playback)
		{
			LimitList assetList = playback.AssetLimitList;
			LimitList groupList = playback.GroupLimitList;

			// Remove from both before unmuting anything.
			if (assetList != null) {
				playback.AssetLimitList = null;
				Remove(s_AssetLimits, assetList, playback);
			}

			if (groupList != null) {
				playback.GroupLimitList = null;
				Remove(s_GroupLimits, groupList, playback);
			}

			// The one unmuted by the asset limit enters its group, so do the group last.
			if (assetList != null) {
				UnmuteNext(assetList);
			}

			if (groupList != null) {
				UnmuteNext(groupList);
			}
		}

		/// <summary>
		/// Returns false if the playback is over the limit.
		/// </summary>
		private static bool EnterAssetLimit(AudioPlayback playback)
		{
			Playback.LimitInstancesInterrupter limit = playback.AssetLimit;
			if (limit == null)
				return true;

			LimitList list = GetOrCreateList(s_AssetLimits, playback.ConductorAsset, limit.Scope, playback.Player);
			list.MaxInstances = Mathf.Max(1, limit.MaxInstances);
			list.FadeOut = limit.FadeOut;

			playback.AssetLimitList = list;
			return Insert(list, playback);
		}

		/// <summary>
		/// Returns false if the playback is over the limit.
		/// </summary>
		private static bool EnterGroupLimit(AudioPlayback playback)
		{
			AudioLimitGroup group = playback.LimitGroup;
			if (group == null)
				return true;

			LimitList list = GetOrCreateList(s_GroupLimits, group, group.Scope, playback.Player);
			list.MaxInstances = Mathf.Max(1, group.MaxInstances);
			list.FadeOut = group.FadeOut;

			// Don't change the order of an already sorted list.
			if (list.Playbacks.Count == 0) {
				list.DropNewest = group.WhenEqualPriority == AudioLimitGroup.EqualPriorityAction.DropNewest;
			}

			playback.GroupLimitList = list;
			return Insert(list, playback);
		}

		private static LimitList GetOrCreateList(Dictionary<LimitPlayerBind, LimitList> limits, UnityEngine.Object limit, AudioPlayerScope scope, AudioPlayer player)
		{
			var key = new LimitPlayerBind(limit, scope == AudioPlayerScope.PerPlayerObject ? player : null);

			if (!limits.TryGetValue(key, out LimitList list)) {
				list = new LimitList() { Key = key };
				limits.Add(key, list);
			}

			return list;
		}

		/// <summary>
		/// Insert the playback at its place. Returns false if that is over the limit.
		/// </summary>
		private static bool Insert(LimitList list, AudioPlayback playback)
		{
			List<AudioPlayback> playbacks = list.Playbacks;

			int index = 0;
			while (index < playbacks.Count && IsMoreImportant(playbacks[index], playback, list.DropNewest)) {
				index++;
			}

			playbacks.Insert(index, playback);

			if (index >= list.MaxInstances)
				return false;

			// Everything after it moved by one, so only one could have been pushed over the limit.
			if (playbacks.Count > list.MaxInstances) {
				PushOut(list, playbacks[list.MaxInstances]);
			}

			return true;
		}

		private static void Remove(Dictionary<LimitPlayerBind, LimitList> limits, LimitList list, AudioPlayback playback)
		{
			list.Playbacks.Remove(playback);

			if (list.Playbacks.Count == 0) {
				limits.Remove(list.Key);
			}
		}

		private static bool IsMoreImportant(AudioPlayback playback, AudioPlayback other, bool dropNewest)
		{
			if (playback.Priority != other.Priority)
				return playback.Priority > other.Priority;

			return dropNewest
				? playback.LimitStartOrder < other.LimitStartOrder
				: playback.LimitStartOrder > other.LimitStartOrder;
		}

		/// <summary>
		/// The playback just went over the limit. Mute it if it repeats, stop it otherwise.
		/// </summary>
		private static void PushOut(LimitList list, AudioPlayback playback)
		{
			if (!playback.Repeat.IsRepeating) {
				// This will also remove it from the lists.
				playback.Player.StopInterruptedPlayback(playback, list.FadeOut);
				return;
			}

			LimitList groupList = playback.GroupLimitList;
			bool leavesGroup = list == playback.AssetLimitList && groupList != null;

			if (leavesGroup) {
				playback.GroupLimitList = null;
				Remove(s_GroupLimits, groupList, playback);
			}

			// May be already muted by its group.
			if (!playback.IsMutedByLimit) {
				playback.SetMutedByLimit(true, list.FadeOut);
				AudioPlayer.RaisePlaybackLimitMuteChanged(playback);
			}

			if (leavesGroup) {
				UnmuteNext(groupList);
			}
		}

		/// <summary>
		/// If a slot was freed, the first muted playback has moved into the last heard position. Unmute it.
		/// </summary>
		private static void UnmuteNext(LimitList list)
		{
			if (list.Playbacks.Count < list.MaxInstances)
				return;

			AudioPlayback next = list.Playbacks[list.MaxInstances - 1];
			if (!next.IsMutedByLimit)
				return;

			// Its player is being disabled and will release it in a moment, which unmutes the one after it.
			if (!next.CanPlayWhenDisabled && (!next.Player.enabled || !next.Player.gameObject.activeInHierarchy))
				return;

			if (list == next.AssetLimitList) {
				// Muted by its group instead.
				if (next.GroupLimitList != null)
					return;

				// There is room in this limit, but not in the group. Stays muted.
				if (!EnterGroupLimit(next))
					return;
			}

			next.SetMutedByLimit(false, list.FadeOut);
			AudioPlayer.RaisePlaybackLimitMuteChanged(next);
		}
	}
}
