using System;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Serialization;

namespace DevLocker.Audio.Playback
{
	[Serializable]
	public class MultipleInterrupters : AudioInterrupter
	{
		[Tooltip("Run each interrupter in order.")]
		[SerializeReference]
		public AudioInterrupter[] Interrupters;

		public override void Interrupt(AudioPlayback playback)
		{
			foreach (AudioInterrupter interrupter in Interrupters) {
				if (interrupter == null) {
					Debug.LogWarning($"Missing interrupter in {nameof(MultipleInterrupters)} for \"{playback.DebugContext}\".", playback.DebugContext);
					continue;
				}

				interrupter.Interrupt(playback);
			}
		}

		public override void OnValidate(UnityEngine.Object context)
		{
			base.OnValidate(context);

			foreach (AudioInterrupter interrupter in Interrupters) {
				interrupter?.OnValidate(context);
			}
		}
	}

	[Serializable]
	public class StopAllInterrupter : AudioInterrupter
	{
		[Tooltip(ScopeTooltip)]
		[FormerlySerializedAs("AllPlayers")]
		public AudioPlayerScope Scope;

		[Tooltip(FadeOutTooltip)]
		public AudioPlaybackSettings.FadeSettings FadeOut;

		public override void Interrupt(AudioPlayback playback)
		{
			if (Scope == AudioPlayerScope.Global) {
				AudioPlayer.StopAllPlayersExcept(playback, FadeOut);
			} else {
				playback.Player.StopAllExcept(playback, FadeOut);
			}
		}
	}

	[Serializable]
	public class StopSameAssetInterrupter : AudioInterrupter
	{
		[Tooltip(ScopeTooltip)]
		[FormerlySerializedAs("AllPlayers")]
		public AudioPlayerScope Scope;

		[Tooltip(FadeOutTooltip)]
		public AudioPlaybackSettings.FadeSettings FadeOut;

		public override void Interrupt(AudioPlayback playback)
		{
			if (playback.ConductorAsset != null) {
				if (Scope == AudioPlayerScope.Global) {
					AudioPlayer.StopAllPlayersFromConductorAsset(playback.ConductorAsset, playback, FadeOut);
				} else {
					playback.Player.StopAllFromConductorAsset(playback.ConductorAsset, playback, FadeOut);
				}
			} else {
				Debug.LogWarning($"Trying to interrupt audio player, but no valid conductor asset was used.", playback.Player);
			}
		}
	}
	
	[Serializable]
	public class StopByAssetsInterrupter : AudioInterrupter
	{
		[Tooltip(ScopeTooltip)]
		[FormerlySerializedAs("AllPlayers")]
		public AudioPlayerScope Scope;

		[Tooltip(FadeOutTooltip)]
		public AudioPlaybackSettings.FadeSettings FadeOut;
		
		[Tooltip("Stops sounds played by any of these assets (" + nameof(AudioPlayerAsset) + " or other).")]
		public UnityEngine.Object[] Assets = Array.Empty<UnityEngine.Object>();

		public override void Interrupt(AudioPlayback playback)
		{
			if (Scope == AudioPlayerScope.Global) {
				AudioPlayer.StopAllPlayersFromAnyConductorAsset(Assets, playback, FadeOut);
			} else {
				playback.Player.StopAllFromAnyConductorAsset(Assets, playback, FadeOut);
			}
		}
		
		public override void OnValidate(UnityEngine.Object context)
		{
			base.OnValidate(context);

			foreach(var asset in Assets) {
				if (asset == null && !ReferenceEquals(asset, null)) {
					Debug.LogWarning($"{context} has missing asset in its stop list.", context);
					break;
				}
			}
		}
	}

	[Serializable]
	public class StopByTagsInterrupter : AudioInterrupter
	{
		[Tooltip(ScopeTooltip)]
		[FormerlySerializedAs("AllPlayers")]
		public AudioPlayerScope Scope;

		[Tooltip(FadeOutTooltip)]
		public AudioPlaybackSettings.FadeSettings FadeOut;

		[Tooltip("Stops sounds whose asset has any of these tags.")]
		public AudioTag[] Tags = Array.Empty<AudioTag>();

		public override void Interrupt(AudioPlayback playback)
		{
			if (Scope == AudioPlayerScope.Global) {
				AudioPlayer.StopAllPlayersWithAnyTag(Tags, playback, FadeOut);
			} else {
				playback.Player.StopAllWithAnyTag(Tags, playback, FadeOut);
			}
		}

		public override void OnValidate(UnityEngine.Object context)
		{
			base.OnValidate(context);

			foreach(var tag in Tags) {
				if (tag == null && !ReferenceEquals(tag, null)) {
					Debug.LogWarning($"{context} has missing tag.", context);
					break;
				}
			}
		}
	}

	/// <summary>
	/// Limits how many instances of the same asset can play at the same time by dropping the oldest ones to make room for the new one.
	/// Dropped sounds are stopped. Repeating ones are muted instead and fade back in when there is room for them again.
	/// To refuse the new one instead, use <see cref="LimitInstancesCondition"/>.
	/// To share a limit between different assets, use <see cref="AudioLimitGroup"/>.
	/// </summary>
	[Serializable]
	public class LimitInstancesInterrupter : AudioInterrupter
	{
		[Min(1)]
		[Tooltip("How many instances of this asset can play at the same time, including the one starting now. The oldest ones over the limit are stopped.\n\n" +
			"Repeating sounds are muted instead of stopped and fade back in when there is room for them again.\n\n" +
			"Other ways to limit instances:\n" +
			" > \"Limit Instances\" condition - counts only the same asset, doesn't play the new one.\n" +
			" > Audio Limit Group - an asset linked in the settings, shares one limit between different assets.")]
		public int MaxInstances = 1;

		[Tooltip("Where to count the instances:\n" +
			" > Per Player Object - only on the player starting this sound, so each player has its own limit.\n" +
			" > Global - on all active players together.")]
		[FormerlySerializedAs("AllPlayers")]
		public AudioPlayerScope Scope;

		[Tooltip("Seconds to fade out the sounds over the limit, and the shape of the fade. 0 is instant.\n\n" +
			"Repeating sounds use it both when they get muted and when they come back.")]
		public AudioPlaybackSettings.FadeSettings FadeOut = new AudioPlaybackSettings.FadeSettings(0.03f);	// Short, just to avoid clicks.

		public override void Interrupt(AudioPlayback playback)
		{
			if (playback.ConductorAsset != null) {
				if (playback.AssetLimit != null && playback.AssetLimit != this) {
					Debug.LogWarning($"More than one {nameof(LimitInstancesInterrupter)} used for \"{playback.DebugContext}\". Only the last one will work.", playback.DebugContext);
				}

				// Only sets the limit, as it has to be checked again when other sounds stop. It is applied right after the interrupters.
				playback.AssetLimit = this;
			} else {
				Debug.LogWarning($"Trying to limit audio instances, but no valid conductor asset was used.", playback.Player);
			}
		}
	}

	[Serializable]
	public class StopByMixerInterrupter : AudioInterrupter
	{
		[Tooltip(ScopeTooltip)]
		[FormerlySerializedAs("AllPlayers")]
		public AudioPlayerScope Scope;

		[Tooltip(FadeOutTooltip)]
		public AudioPlaybackSettings.FadeSettings FadeOut;

		[Tooltip("Stops sounds routed to any of these mixer groups or their child groups.")]
		public AudioMixerGroup[] OutputMixers = Array.Empty<AudioMixerGroup>();

		public override void Interrupt(AudioPlayback playback)
		{
			if (Scope == AudioPlayerScope.Global) {
				AudioPlayer.StopAllPlayersWithAnyOutputMixer(OutputMixers, playback, FadeOut);
			} else {
				playback.Player.StopAllWithAnyOutputMixer(OutputMixers, playback, FadeOut);
			}
		}

		public override void OnValidate(UnityEngine.Object context)
		{
			base.OnValidate(context);

			if (OutputMixers == null)
				return;

			foreach (var outputMixer in OutputMixers) {
				if (outputMixer == null && !ReferenceEquals(outputMixer, null)) {
					Debug.LogWarning($"{context} has missing output mixer.", context);
					break;
				}
			}
		}
	}

}
