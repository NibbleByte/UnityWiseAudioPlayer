using System;
using UnityEngine;
using UnityEngine.Audio;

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
		[Tooltip(AllPlayersTooltip)]
		public bool AllPlayers;

		[Tooltip(FadeOutTooltip)]
		public AudioPlaybackSettings.FadeSettings FadeOut;

		public override void Interrupt(AudioPlayback playback)
		{
			if (AllPlayers) {
				AudioPlayer.StopAllPlayersExcept(playback, FadeOut);
			} else {
				playback.Player.StopAllExcept(playback, FadeOut);
			}
		}
	}

	[Serializable]
	public class StopSameAssetInterrupter : AudioInterrupter
	{
		[Tooltip(AllPlayersTooltip)]
		public bool AllPlayers;

		[Tooltip(FadeOutTooltip)]
		public AudioPlaybackSettings.FadeSettings FadeOut;

		public override void Interrupt(AudioPlayback playback)
		{
			if (playback.ConductorAsset != null) {
				if (AllPlayers) {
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
		[Tooltip(AllPlayersTooltip)]
		public bool AllPlayers;

		[Tooltip(FadeOutTooltip)]
		public AudioPlaybackSettings.FadeSettings FadeOut;
		
		[Tooltip("Stops sounds played by any of these assets (" + nameof(AudioPlayerAsset) + " or other).")]
		public UnityEngine.Object[] Assets = Array.Empty<UnityEngine.Object>();

		public override void Interrupt(AudioPlayback playback)
		{
			if (AllPlayers) {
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
		[Tooltip(AllPlayersTooltip)]
		public bool AllPlayers;

		[Tooltip(FadeOutTooltip)]
		public AudioPlaybackSettings.FadeSettings FadeOut;

		[Tooltip("Stops sounds whose asset has any of these tags.")]
		public AudioTag[] Tags = Array.Empty<AudioTag>();

		public override void Interrupt(AudioPlayback playback)
		{
			if (AllPlayers) {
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
	/// Limits how many instances of the same asset can play at the same time by stopping the oldest ones to make room for the new one.
	/// To refuse the new one instead, use <see cref="LimitInstancesCondition"/>.
	/// To share a limit between different assets, use <see cref="AudioLimitGroup"/>.
	/// </summary>
	[Serializable]
	public class LimitInstancesInterrupter : AudioInterrupter
	{
		[Min(1)]
		[Tooltip("How many instances of this asset can play at the same time, including the one starting now. The oldest ones over the limit are stopped.\n\n" +
			"Other ways to limit instances:\n" +
			" > \"Limit Instances\" condition - counts only the same asset, doesn't play the new one.\n" +
			" > Audio Limit Group - an asset linked in the settings, shares one limit between different assets.")]
		public int MaxInstances = 1;

		[Tooltip("Count and stop instances on all active players. If off, only on the player starting this sound.")]
		public bool AllPlayers;

		[Tooltip(FadeOutTooltip)]
		public AudioPlaybackSettings.FadeSettings FadeOut = new AudioPlaybackSettings.FadeSettings(0.03f);	// Short, just to avoid clicks.

		public override void Interrupt(AudioPlayback playback)
		{
			if (playback.ConductorAsset != null) {
				AudioPlayer.StopOldestInstances(playback, MaxInstances, AllPlayers, FadeOut);
			} else {
				Debug.LogWarning($"Trying to limit audio instances, but no valid conductor asset was used.", playback.Player);
			}
		}
	}

	[Serializable]
	public class StopByMixerInterrupter : AudioInterrupter
	{
		[Tooltip(AllPlayersTooltip)]
		public bool AllPlayers;

		[Tooltip(FadeOutTooltip)]
		public AudioPlaybackSettings.FadeSettings FadeOut;

		[Tooltip("Stops sounds routed to any of these mixer groups or their child groups.")]
		public AudioMixerGroup[] OutputMixers = Array.Empty<AudioMixerGroup>();

		public override void Interrupt(AudioPlayback playback)
		{
			if (AllPlayers) {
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
