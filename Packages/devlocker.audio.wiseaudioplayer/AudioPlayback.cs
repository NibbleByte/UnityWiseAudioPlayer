using DevLocker.Audio.Utils;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace DevLocker.Audio
{
	/// <summary>
	/// Where a conductor keeps its state between plays, such as shuffle order or last clip played.
	/// See <see cref="AudioPlayback.GetConductorStateValue{T}"/>.
	/// </summary>
	public enum ConductorStateScope
	{
		PerPlayer,
		PerAsset,
	}

	/// <summary>
	/// Which players are affected, for example when stopping or limiting sounds.
	/// </summary>
	public enum AudioPlayerScope
	{
		/// <summary>
		/// Only the <see cref="AudioPlayer"/> starting the sound.
		/// </summary>
		PerPlayerObject = 0,

		/// <summary>
		/// All active players.
		/// </summary>
		Global = 1,
	}

	/// <summary>
	/// Shape of a volume fade.
	/// See <see cref="AudioVolumeUtils.EvaluateFadeCurve"/>.
	/// </summary>
	public enum AudioFadeCurve
	{
		Linear = 0,

		// Fade in rises fast at the start, then levels off.
		Log3 = 1,
		Sine = 2,
		Log1 = 3,

		// Fade in rises fast at the start and the end, slower in the middle.
		InvSCurve = 4,

		// Fade in rises slowly at the start and the end, faster in the middle.
		SCurve = 5,

		// Fade in starts slowly, then rises fast at the end.
		Exp1 = 6,
		SineRecip = 7,
		Exp3 = 8,
	}

	/// <summary>
	/// Settings used when playing conductors - via <see cref="AudioPlayerAsset"/> or standalone via <see cref="AudioPlayer.PlayConductor"/>.
	/// They override the <see cref="AudioPlayer"/> settings.
	/// </summary>
	[Serializable]
	public struct AudioPlaybackSettings
	{
		public enum RepeatMode
		{
			Once = 0,
			Loop = 1,

			LoopWithInterval = 4,
		}

		[Serializable]
		public struct RepeatSettings
		{
			public RepeatMode Mode;

			[Tooltip("Seconds of silence after the sound finishes before it plays again. A random value between Min and Max is picked each time.")]
			public float MinSeconds;
			[Tooltip("Seconds of silence after the sound finishes before it plays again. A random value between Min and Max is picked each time.")]
			public float MaxSeconds;

			public float RollInterval() => Mode == RepeatMode.LoopWithInterval ? UnityEngine.Random.Range(MinSeconds, MaxSeconds) : 0f;

			public bool IsRepeating => Mode != RepeatMode.Once;

			public bool IsOnce => Mode == RepeatMode.Once;
			public bool IsLoop => Mode == RepeatMode.Loop;
			public bool IsInterval => Mode == RepeatMode.LoopWithInterval;

			public void OnValidate(UnityEngine.Object context)
			{
#if UNITY_EDITOR
				if (MinSeconds < 0f) {
					MinSeconds = 0f;
					UnityEditor.EditorUtility.SetDirty(context);
				}

				if (MaxSeconds < MinSeconds) {
					MaxSeconds = MinSeconds;
					UnityEditor.EditorUtility.SetDirty(context);
				}
#endif
			}
		}

		[Serializable]
		public struct FadeSettings
		{
			[Min(0f)]
			[Tooltip("Seconds to fade. 0 means no fade.")]
			public float Duration;

			[Tooltip("Shape of the fade.")]
			public AudioFadeCurve Curve;

			public bool IsUsed => Duration > 0f;

			public FadeSettings(float duration, AudioFadeCurve curve = AudioFadeCurve.Linear)
			{
				Duration = duration;
				Curve = curve;
			}

			public void OnValidate(UnityEngine.Object context)
			{
	#if UNITY_EDITOR
				if (Duration < 0f) {
					Duration = 0f;
					UnityEditor.EditorUtility.SetDirty(context);
				}
	#endif
			}
		}

		[Tooltip("How the sound repeats. Loop With Interval adds seconds of silence after each play.\n\nSome conductors ignore this and loop on their own.\nOverrides the AudioPlayer setting.")]
		public RepeatSettings Repeat;

		[SerializeReference]
		[Tooltip("Optional. When this asset is played (immediately, before Delay), stops other sounds that match the chosen rule. Leave empty to not interrupt anything.")]
		public AudioInterrupter Interrupter;

		[Tooltip("Seconds to wait before the asset starts. Not repeated when looping.")]
		public float Delay;

		[Tooltip("Seconds to fade the volume in from silence when the asset starts (after Delay), and the shape of the fade.\n" +
			"Not repeated when looping. Pausing the player pauses the fade too.\n\n" +
			" > Log3, Sine, Log1 - rise fast at the start, then level off.\n" +
			" > Linear - steady rise.\n" +
			" > SCurve - slow at the start and the end. InvSCurve - the opposite.\n" +
			" > Exp1, SineRecip, Exp3 - start slowly, rise fast at the end.")]
		public FadeSettings FadeIn;

		[Tooltip("Mixer group to output to. Overrides the AudioPlayer's mixer. If empty, uses the template's mixer.")]
		public AudioMixerGroup OutputMixer;

		[Tooltip("AudioSource (prefab or scene object) whose settings are copied to the playing source. Overrides the player's template.\nYou can have audio filter components attached too, but the player must use " + nameof(AudioPlayer.AudioSourcesPoolMode.GlobalPool) + " as pool mode!")]
		public AudioSource Template;

		public const int MinPriority = -128;
		public const int MaxPriority = 128;

		[Range(MinPriority, MaxPriority)]
		[Tooltip("How important this sound is, 0 is normal. When too many sounds are playing, the ones with the lowest priority are dropped first.\n\n" +
			"Used by the Limit Group and by Unity when it runs out of real voices.")]
		public int Priority;
		
		[Tooltip("Optional. Limits how many sounds can play at the same time, shared by all assets linking the same group.")]
		public AudioLimitGroup LimitGroup;

		[Tooltip("Tags for grouping this asset's sounds, e.g. to interrupt them by tag.")]
		public AudioTag[] Tags;

		/// <summary>
		/// The <see cref="Priority"/> converted to the reversed scale of <see cref="AudioSource.priority"/>: from 255 (lowest) to 0 (highest), 128 is normal.
		/// </summary>
		public int GetAudioSourcePriority() => 128 - Mathf.Clamp(Priority, MinPriority, MaxPriority);

		/// <summary>
		/// The <see cref="OutputMixer"/> or the <see cref="Template"/>'s mixer if empty.
		/// </summary>
		public AudioMixerGroup GetEffectiveOutputMixer()
		{
			if (OutputMixer)
				return OutputMixer;

			if (Template)
				return Template.outputAudioMixerGroup;

			return null;
		}

		public void OnValidate(UnityEngine.Object context)
		{
			Repeat.OnValidate(context);
			FadeIn.OnValidate(context);

			if (Interrupter != null) {
				Interrupter.OnValidate(context);
			}
		}
	}

	/// <summary>
	/// Responsible for playing the desired audio.
	/// Inherit to have custom behaviour.
	///
	/// Can be played via <see cref="AudioPlayerAsset"/> or standalone via <see cref="AudioPlayer.PlayConductor"/>.
	/// Use <see cref="AudioPlayback.GetConductorStateValue{T}"/> and
	/// <see cref="AudioPlayback.SetConductorStateValue"/> to persist state.
	/// </summary>
	[Serializable]
	public abstract class AudioConductor
	{
		/// <summary>
		/// Explains the <see cref="ConductorStateScope"/> options. Append it to the tooltip of the state scope field implementations may have.
		/// </summary>
		protected const string StateScopeTooltip =
			" > Per Player - each player keeps its own state.\n" +
			" > Per Asset - all players of this asset share the state.\n\n" +
			"For example, should the pitch go up no matter which barrel you hit, or should each barrel (player) track its own pitch sequence?";

		public abstract IEnumerator Play(AudioPlayback playback);

		/// <summary>
		/// Context is the object owning this conductor.
		/// If you keep conductors in your own assets, call this from their OnValidate().
		/// </summary>
		public virtual void OnValidate(UnityEngine.Object context) { }
	}

	/// <summary>
	/// Condition that decides whether its conductor can be played. See <see cref="ConductorEntry"/>.
	/// </summary>
	[Serializable]
	public abstract class AudioCondition
	{
		public abstract bool IsAllowed(object context, AudioPlayback playback);

		public virtual void OnValidate(UnityEngine.Object context) { }
	}

	/// <summary>
	/// Settings of an audio filter component, added to the sound while its conductor plays. See <see cref="ConductorEntry"/>.
	/// Inherit <see cref="AudioFilterSettings{T}"/> to make your own.
	/// </summary>
	[Serializable]
	public abstract class AudioFilterSettings
	{
		/// <summary>
		/// Append it to the tooltip of the <see cref="FloatRange"/> fields.
		/// </summary>
		protected const string RangeTooltip = "Random value between min and max, picked every time the conductor starts. Same min and max means a fixed value.";

		/// <summary>
		/// The component that does the filtering. It is added to the playing source.
		/// </summary>
		public abstract Type ComponentType { get; }

		public abstract void Apply(Behaviour component);

		public virtual void OnValidate(UnityEngine.Object context) { }
	}

	/// <summary>
	/// Inherit to have settings for your own filter. Name it after the component, e.g. RadioFilter and RadioFilterSettings. The component can be one of the Unity filters or your own with OnAudioFilterRead().
	/// </summary>
	[Serializable]
	public abstract class AudioFilterSettings<T> : AudioFilterSettings where T : Behaviour
	{
		public sealed override Type ComponentType => typeof(T);

		public sealed override void Apply(Behaviour component) => Setup((T)component);

		/// <summary>
		/// Set all the values of the component every time, because it is reused and may have the values of the previous sound.
		/// </summary>
		protected abstract void Setup(T filter);
	}

	/// <summary>
	/// Conductor with everything that belongs to it: when it can be played and how it is filtered.
	/// </summary>
	[Serializable]
	public struct ConductorEntry
	{
		[Tooltip("Responsible for playing the desired audio.")]
		[SerializeReference]
		public AudioConductor Conductor;

		[Tooltip("All conditions must pass for this conductor to be used. The first conductor whose conditions all pass is played.")]
		[SerializeReference]
		public AudioCondition[] Conditions;

		[Tooltip("Optional. Filters to add to the sound while this conductor plays, applied in this order. Use one of each type.\n\n" +
			"The template's filters are kept, but if it has one of the same type, this one is used instead.\n\n" +
			"The player must use " + nameof(AudioPlayer.AudioSourcesPoolMode.GlobalPool) + " as pool mode!")]
		[SerializeReference]
		public AudioFilterSettings[] Filters;

		public void OnValidate(UnityEngine.Object context)
		{
			Conductor?.OnValidate(context);

			if (Conditions != null) {
				foreach (AudioCondition condition in Conditions) {
					condition?.OnValidate(context);
				}
			}

			if (Filters != null) {
				for (int i = 0; i < Filters.Length; i++) {
					AudioFilterSettings filter = Filters[i];
					if (filter == null)
						continue;

					filter.OnValidate(context);

					if (Array.FindIndex(Filters, f => f != null && f.ComponentType == filter.ComponentType) != i) {
						Debug.LogWarning($"\"{context.name}\" has more than one filter using {filter.ComponentType.Name} on the same conductor. Only the first one is used.", context);
					}
				}
			}
		}
	}

	/// <summary>
	/// Invoked when a new playback is started (immediately, before its delay) to stop other playing sounds.
	/// The same instance is shared by all playbacks of the asset, so keep implementations stateless.
	/// </summary>
	[Serializable]
	public abstract class AudioInterrupter
	{
		/// <summary>
		/// Tooltip for the fade out field implementations may have.
		/// </summary>
		protected const string FadeOutTooltip = "Seconds to fade out the interrupted sounds, and the shape of the fade. 0 stops them instantly.";

		/// <summary>
		/// Tooltip for the <see cref="AudioPlayerScope"/> field implementations may have.
		/// </summary>
		protected const string ScopeTooltip = "Where to stop the matching sounds:\n" +
			" > Per Player Object - only on the player starting this sound.\n" +
			" > Global - on all active players.";

		public abstract void Interrupt(AudioPlayback playback);

		public virtual void OnValidate(UnityEngine.Object context) { }
	}

	/// <summary>
	/// Represents audio playback in progress.
	/// </summary>
	public class AudioPlayback
	{
		/// <summary>
		/// Implement on your own asset (the one you pass as conductor asset to <see cref="AudioPlayer.PlayConductor(AudioPlaybackSettings, ConductorEntry[], UnityEngine.Object)"/>)
		/// when its sounds may actually play under a different <see cref="ConductorAsset"/>.
		/// For example, a game asset that sometimes plays a shared <see cref="AudioPlayerAsset"/> instead of its own conductors.
		///
		/// Interrupters that stop by asset (<see cref="Playback.StopSameAssetInterrupter"/>, <see cref="Playback.StopByAssetsInterrupter"/>)
		/// then treat the aliases as the same asset, so listing your asset also stops playbacks of its aliases.
		/// Conductor state (<see cref="ConductorStateScope.PerAsset"/>) is not shared between aliases.
		/// </summary>
		public interface IConductorAssetAliases
		{
			/// <summary>
			/// Other assets whose playbacks count as this asset's. Can be empty. Don't return this asset itself.
			/// </summary>
			IEnumerable<UnityEngine.Object> GetConductorAssetAliases();
		}
		
		/// <summary>
		/// The asset the conductor is coming from: the <see cref="AudioPlayerAsset"/>, or the asset passed to
		/// <see cref="AudioPlayer.PlayConductor(AudioPlaybackSettings, ConductorEntry[], UnityEngine.Object)"/>. Null if none was given.
		/// Used with interrupters. Custom assets can implement <see cref="IConductorAssetAliases"/>), if needed.
		/// </summary>
		public UnityEngine.Object ConductorAsset { get; internal set; }
		
		public readonly AudioPlayer.AudioSourcesPoolMode SourcesPoolMode;
		public AudioPlayer Player { get; internal set; }
		public AudioSource AudioSource { get; internal set; }
		public AudioConductor Conductor { get; internal set; }
		public bool HasConductorFinished { get; internal set; }
		public readonly float StartTimeUnscaled;

		public bool IsPlaying => AudioSource != null && (!HasConductorFinished || (AudioSource.isPlaying || IsPaused) || (!IsUsingConductors && Repeat.IsInterval));
		public bool IsPaused => Player && Player.IsPaused;	// When AudioSource is paused, isPlaying returns false. No isPaused property, so we have to track this ourselves :(
		public bool IsUsingConductors { get; internal set; }    // True when playing conductors (asset or standalone), false for a plain AudioResource.

		/// <summary>
		/// Fading out after being stopped. Will be released when the fade finishes.
		/// </summary>
		public bool IsStopping => StopFadeCoroutine != null;

		/// <summary>
		/// Won't finish on its own: it uses the repeat setting or its conductor does the looping.
		/// </summary>
		internal bool IsLooping => Repeat.IsRepeating || (AudioSource && AudioSource.loop) || Conductor is Playback.LoopSequenceOverlappingConductor;

		/// <summary>
		/// Nothing is sounding yet: waiting for the delay, the repeat interval or for the conditions of a repeating asset to pass.
		/// </summary>
		public bool IsWaitingToPlay => !HasConductorFinished && Conductor == null && AudioSource != null && !AudioSource.isPlaying;

		public AudioPlaybackSettings.RepeatSettings Repeat { get; internal set; }
		public AudioMixerGroup OutputMixer => AudioSource ? AudioSource.outputAudioMixerGroup : null;
		public AudioSource Template { get; internal set; }
		
		/// <summary>
		/// See <see cref="AudioPlaybackSettings.Priority"/>. Always 0 for a plain AudioResource.
		/// </summary>
		public int Priority { get; internal set; }

		/// <summary>
		/// Volume set by the conductor (including the player's volume), before any fades.
		/// Conductors should set this instead of <see cref="AudioSource.volume"/>, so fades are applied on top.
		/// </summary>
		public float Volume
		{
			get => m_Volume;
			set {
				m_Volume = value;
				ApplyVolume();
			}
		}
		private float m_Volume = 1f;

		public AudioTag[] Tags { get; internal set; } = Array.Empty<AudioTag>();
		public AudioLimitGroup LimitGroup { get; internal set; }

		/// <summary>
		/// Repeating sound that is over its limit. It keeps running silently and fades back in when there is room for it.
		/// See <see cref="AudioLimitGroup"/> and <see cref="Playback.LimitInstancesInterrupter"/>.
		/// </summary>
		public bool IsMutedByLimit { get; private set; }

		// Limit for the instances of the same asset. Set by the interrupter itself, null if not used.
		internal Playback.LimitInstancesInterrupter AssetLimit;

		// Managed by the AudioLimiter. Null if not in such a limit at the moment.
		internal AudioLimiter.LimitList AssetLimitList;
		internal AudioLimiter.LimitList GroupLimitList;
		internal long LimitStartOrder;		// Which one started first, even if in the same frame.

		/// <summary>
		/// Added next to the global pool sources to run the playback coroutines there, as Unity stops those on the player when its object gets inactive.
		/// </summary>
		internal class GlobalAudioCoroutinesRunner : MonoBehaviour
		{
		}

		internal MonoBehaviour CoroutineRunner;	// Player or AudioCoroutinesRunner, depends on the player settings when the sound started.

		/// <summary>
		/// Can this sound continue while its player is disabled? See <see cref="AudioPlayer.KeepPlayingWhenDisabledForGlobalPool"/>.
		/// </summary>
		internal bool CanPlayWhenDisabled => CoroutineRunner is GlobalAudioCoroutinesRunner;

		// Gains multiplied with the volume. Separate, so the fades don't fight each other or the conductor.
		internal enum FadeGain
		{
			FadeIn,			// Fade in at the start of the playback.
			Interruption,	// Fade out on stop or pause, back in on unpause.
			Limit,			// Silent while muted by a limit.
		}
		private float m_FadeInGain = 1f;
		private float m_InterruptionGain = 1f;
		private float m_LimitGain = 1f;

		internal Coroutine ConductorCoroutine;
		internal Coroutine StopFadeCoroutine;
		internal Coroutine PauseFadeCoroutine;
		internal Coroutine FadeInCoroutine;
		internal Coroutine LimitFadeCoroutine;

		internal float NextPlayTime;						// For LoopWithInterval mode.
		internal bool LastIsPlayingForLoopWithInterval;		// For LoopWithInterval mode.

		internal bool WasCancelled;

		/// <summary>
		/// Used by conductors to persist state per asset between usages. For example: don't repeat last clip. Try to use unique key names.
		/// </summary>
#if UNITY_6000_7_OR_NEWER
		[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
		private static Dictionary<ConductorStateKey, object> s_ConductorsPerAssetStateStorage = new Dictionary<ConductorStateKey, object>();

		/// <summary>
		/// Used by conductors to persist state per playback. Will be lost after playback finishes.
		/// Useful for communication with the running conductor.
		/// </summary>
		private Dictionary<string, object> m_ConductorsPlaybackStateStorage = new Dictionary<string, object>();

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ClearStaticsCache()
		{
			s_ConductorsPerAssetStateStorage = new Dictionary<ConductorStateKey, object>();
		}

		public AudioPlayback(AudioPlayer player, AudioSource audioSource, AudioPlayer.AudioSourcesPoolMode poolMode, float startTimeUnscaled)
		{
			SourcesPoolMode = poolMode;
			Player = player;
			AudioSource = audioSource;
			StartTimeUnscaled = startTimeUnscaled;

			CoroutineRunner = Player;
		}

		public void Stop(AudioPlaybackSettings.FadeSettings fadeOut)
		{
			if (Player) {
				Player.Stop(this, fadeOut);
			}
		}

		#region Conductor State Helpers

		/// <summary>
		/// True if this playback's <see cref="ConductorAsset"/> is <paramref name="asset"/>,
		/// or one of the aliases <paramref name="asset"/> declares via <see cref="IConductorAssetAliases"/>.
		/// </summary>
		public bool IsFromConductorAsset(UnityEngine.Object asset)
		{
			if (ConductorAsset == null || asset == null)
				return false;

			if (ConductorAsset == asset)
				return true;

			if (asset is IConductorAssetAliases aliases) {
				foreach (UnityEngine.Object alias in aliases.GetConductorAssetAliases()) {
					if (alias != null && alias == ConductorAsset)
						return true;
				}
			}

			return false;
		}

		/// <summary>
		/// True if <see cref="IsFromConductorAsset"/> matches any of the <paramref name="assets"/>.
		/// </summary>
		public bool IsFromAnyConductorAsset(UnityEngine.Object[] assets)
		{
			foreach (UnityEngine.Object asset in assets) {
				if (IsFromConductorAsset(asset))
					return true;
			}

			return false;
		}

		/// <summary>
		/// Object to use as context for logs - the <see cref="ConductorAsset"/> if available, else the <see cref="Player"/>.
		/// </summary>
		public UnityEngine.Object DebugContext => ConductorAsset != null ? ConductorAsset : Player;

		/// <summary>
		/// Get conductor state value, kept per player or per asset depending on <paramref name="scope"/>. Used by conductors.
		/// </summary>
		public T GetConductorStateValue<T>(ConductorStateScope scope, string keyName, T defaultValue)
		{
			if (Conductor == null)
				throw new InvalidOperationException($"Trying to get conductor state value for \"{keyName}\", but no valid conductor is set.");

			switch (scope) {
				case ConductorStateScope.PerPlayer:
					return Player.GetConductorStateValue(Conductor, ConductorAsset, keyName, defaultValue);

				case ConductorStateScope.PerAsset:
					return GetConductorStateValuePerAsset(Conductor, ConductorAsset, keyName, defaultValue);

				default:
					throw new ArgumentOutOfRangeException(nameof(scope), scope, null);
			}
		}

		/// <summary>
		/// Get conductor state value that is saved per asset.
		/// </summary>
		public static T GetConductorStateValuePerAsset<T>(AudioConductor conductor, UnityEngine.Object asset, string keyName, T defaultValue)
		{
			bool found = s_ConductorsPerAssetStateStorage.TryGetValue(new ConductorStateKey(conductor, asset, keyName), out object objValue);
			return found ? (T)objValue : defaultValue;
		}

		/// <summary>
		/// Get conductor state value that is saved on this playback. Values are lost when playback ends.
		/// Useful for communication with the running conductor.
		/// </summary>
		public T GetConductorPlaybackStateValue<T>(string keyName, T defaultValue)
		{
			bool found = m_ConductorsPlaybackStateStorage.TryGetValue(keyName, out object objValue);
			return found ? (T)objValue : defaultValue;
		}

		/// <summary>
		/// Set conductor state value, kept per player or per asset depending on <paramref name="scope"/>. Used by conductors.
		/// </summary>
		public void SetConductorStateValue(ConductorStateScope scope, string keyName, object value)
		{
			if (Conductor == null)
				throw new InvalidOperationException($"Trying to set conductor state value for \"{keyName}\", but no valid conductor is set.");

			switch (scope) {
				case ConductorStateScope.PerPlayer:
					Player.SetConductorStateValue(Conductor, ConductorAsset, keyName, value);
					break;

				case ConductorStateScope.PerAsset:
					SetConductorStateValuePerAsset(Conductor, ConductorAsset, keyName, value);
					break;

				default:
					throw new ArgumentOutOfRangeException(nameof(scope), scope, null);
			}
		}

		/// <summary>
		/// Set conductor state value that is saved per asset.
		/// </summary>
		public static void SetConductorStateValuePerAsset(AudioConductor conductor, UnityEngine.Object asset, string keyName, object value)
		{
			s_ConductorsPerAssetStateStorage[new ConductorStateKey(conductor, asset, keyName)] = value;
		}

		/// <summary>
		/// Set conductor state value that is saved on this playback. Values are lost when playback ends.
		/// Useful for communication with the running conductor.
		/// </summary>
		public void SetConductorPlaybackStateValue(string keyName, object value)
		{
			m_ConductorsPlaybackStateStorage[keyName] = value;
		}

		/// <summary>
		/// Set all conductor state values of given type that are saved per asset.
		/// </summary>
		public static void SetConductorStateValueForTypePerAsset(Type conductorType, UnityEngine.Object asset, string keyName, object value)
		{
			string assetName = asset ? asset.name : null;
			ulong assetId = asset ? ConductorStateKey.GetId(asset) : 0;

			var matchedKeys = new List<ConductorStateKey>();

			foreach (var conductorKey in s_ConductorsPerAssetStateStorage.Keys) {
				if (conductorKey.KeyName == keyName &&
				    conductorType.IsAssignableFrom(conductorKey.ConductorType) &&
					// No conductor id.
					conductorKey.AssetName == assetName &&
				    conductorKey.AssetId == assetId
				    ) {
					matchedKeys.Add(conductorKey);
				}
			}

			foreach (var key in matchedKeys) {
				s_ConductorsPerAssetStateStorage[key] = value;
			}
		}

		// Yes, this could have been just bunch of tokens concatenated in a string,
		// but this way I can easily process the individual tokens, instead of parsing the string every time.
		// Makes code clearer, less garbage.
		internal struct ConductorStateKey : IEquatable<ConductorStateKey>
		{
			public string KeyName;

			public Type ConductorType;
			public int ConductorId;

			public string AssetName;
			public ulong AssetId;

			public static ulong GetId(UnityEngine.Object obj)
			{
#if UNITY_6000_4_OR_NEWER
				return EntityId.ToULong(obj.GetEntityId());
#else
				return unchecked((ulong)obj.GetInstanceID());
#endif
			}

			public ConductorStateKey(AudioConductor conductor, UnityEngine.Object asset, string keyName)
			{
				KeyName = keyName;

				ConductorType = conductor.GetType();
				ConductorId = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(conductor);

				AssetName = asset ? asset.name : null;
				AssetId = asset ? GetId(asset) : 0;
			}

			public bool Equals(ConductorStateKey other)
				=> KeyName == other.KeyName &&

				   ConductorType == other.ConductorType &&
				   ConductorId == other.ConductorId &&

				   AssetName == other.AssetName &&
				   AssetId == other.AssetId
				   ;

			public override bool Equals(object obj) => obj is ConductorStateKey other && Equals(other);

			public override int GetHashCode()
				=> HashCode.Combine(KeyName, ConductorType, ConductorId, AssetName, AssetId);
		}

		#endregion

		#region Direct Play for Conductors

		/// <summary>
		/// Used by <see cref="AudioConductor"/> to play sound without changing the player properties.
		/// This way, the <see cref="Editor.AudioPlayerMonitorWindow"/> will show the correct sound.
		/// </summary>
		public void PlayClip(AudioClip clip, float volume = 1.0f, float pitch = 1.0f)
		{
			if (clip == null)
				throw new ArgumentNullException();

			AudioSource.clip = clip;
			AudioSource.pitch = pitch;

			Volume = volume * Player.Volume;
			AudioSource.Play();
		}

		/// <summary>
		/// Used by <see cref="AudioConductor"/> when PlayOneShot() needs to be used.
		/// </summary>
		public void PlayClipOneShot(AudioClip clip, float volume = 1.0f)
		{
			if (clip == null)
				throw new ArgumentNullException();

			// So it shows up correctly in the audio monitor window.
			AudioSource.clip = clip;
			Volume = volume * Player.Volume;

			AudioSource.PlayOneShot(clip);
		}

		/// <summary>
		/// Used by <see cref="AudioConductor"/> to play sound without changing the player properties.
		/// This way, the <see cref="Editor.AudioPlayerMonitorWindow"/> will show the correct sound.
		/// </summary>
		public void PlayClip(ClipWithVolume clipPair, float pitch = 1.0f, int volumeOffsetDB = 0)
		{
			if (clipPair.Clip == null)
				throw new ArgumentNullException();

			AudioSource.clip = clipPair.Clip;
			AudioSource.pitch = pitch;

			// Rolls the volume randomization range (if used), so call it only once.
			float volume = clipPair.GetPlayVolume(volumeOffsetDB);

			Volume = volume * Player.Volume;
			AudioSource.Play();
		}

		/// <summary>
		/// Used by <see cref="AudioConductor"/> to play sound without changing the player properties.
		/// This way, the <see cref="Editor.AudioPlayerMonitorWindow"/> will show the correct sound.
		/// </summary>
		public void PlayClip(ClipWithVolumePitch clipPair, int volumeOffsetDB = 0, int pitchOffsetCents = 0)
		{
			if (clipPair.Clip == null)
				throw new ArgumentNullException();

			AudioSource.clip = clipPair.Clip;

			// Pitch range has priority over the pitches list.
			// No variation and no offset means pitch of 0 cents, i.e. 1f - resets the pitch in case it was changed by the last user.
			AudioSource.pitch = Mathf.Pow(AudioPlayerUtils.CentPitchSize, clipPair.GetRandomPitch(pitchOffsetCents));

			// Rolls the volume randomization range (if used), so call it only once.
			float volume = clipPair.GetPlayVolume(volumeOffsetDB);

			Volume = volume * Player.Volume;
			AudioSource.Play();
		}

		/// <summary>
		/// Used by <see cref="AudioConductor"/> to play sound without changing the player properties.
		/// This way, the <see cref="Editor.AudioPlayerMonitorWindow"/> will show the correct sound.
		/// </summary>
		public void PlayResource(AudioResource resource, float pitch = 1.0f)
		{
			if (resource == null)
				throw new ArgumentNullException();

			AudioSource.resource = resource;
			AudioSource.pitch = pitch;

			AudioSource.Play();
		}

		/// <summary>
		/// Used by <see cref="AudioConductor"/> to play sound without changing the player properties.
		/// This way, the <see cref="Editor.AudioPlayerMonitorWindow"/> will show the correct sound.
		/// </summary>
		public void PlayResource(ResourceWithVolume resourcePair, float pitch = 1.0f, int volumeOffsetDB = 0)
		{
			if (resourcePair.Resource == null)
				throw new ArgumentNullException();

			AudioSource.resource = resourcePair.Resource;
			AudioSource.pitch = pitch;

			// Rolls the volume randomization range (if used).
			Volume = resourcePair.GetPlayVolume(volumeOffsetDB) * Player.Volume;
			AudioSource.Play();
		}

		#endregion

		#region Coroutines

		// All coroutines of the playback must go through here. Stopping has to be done on the same runner.
		internal Coroutine StartCoroutine(IEnumerator routine) => CoroutineRunner.StartCoroutine(routine);

		internal void StopConductorCoroutine()
		{
			if (ConductorCoroutine != null) {
				CoroutineRunner.StopCoroutine(ConductorCoroutine);
				ConductorCoroutine = null;
			}
		}

		internal void StopPauseFadeCoroutine()
		{
			if (PauseFadeCoroutine != null) {
				CoroutineRunner.StopCoroutine(PauseFadeCoroutine);
				PauseFadeCoroutine = null;
			}
		}

		internal void StopStopFadeCoroutine()
		{
			if (StopFadeCoroutine != null) {
				CoroutineRunner.StopCoroutine(StopFadeCoroutine);
				StopFadeCoroutine = null;
			}
		}

		internal void StopFadeInCoroutine()
		{
			if (FadeInCoroutine != null) {
				CoroutineRunner.StopCoroutine(FadeInCoroutine);
				FadeInCoroutine = null;
			}
		}

		internal void StopLimitFadeCoroutine()
		{
			if (LimitFadeCoroutine != null) {
				CoroutineRunner.StopCoroutine(LimitFadeCoroutine);
				LimitFadeCoroutine = null;
			}
		}

		/// <summary>
		/// Mutes or unmutes the playback when it goes over or back under a limit. The fade waits while the player is paused.
		/// </summary>
		internal void SetMutedByLimit(bool mute, AudioPlaybackSettings.FadeSettings fade)
		{
			IsMutedByLimit = mute;

			StopLimitFadeCoroutine();

			// Nothing to fade if not sounding yet.
			if (mute && (!fade.IsUsed || IsWaitingToPlay)) {
				SetGain(FadeGain.Limit, 0f);
				return;
			}

			// Unmuting with no fade still waits a frame. When several sounds are stopped together,
			// the first one may unmute the next, which must stay silent as it is about to be stopped too.
			float duration = Mathf.Max(fade.Duration, 0.0001f);

			LimitFadeCoroutine = StartCoroutine(FadeGainCrt(FadeGain.Limit, mute ? 0f : 1f, duration, fade.Curve, waitWhilePaused: true, () => LimitFadeCoroutine = null));
		}

		/// <summary>
		/// Starts the playback silent and fades it in. The fade waits while the player is paused.
		/// </summary>
		internal void StartFadeIn(AudioPlaybackSettings.FadeSettings fadeIn)
		{
			StopFadeInCoroutine();

			if (!fadeIn.IsUsed)
				return;

			SetGain(FadeGain.FadeIn, 0f);
			FadeInCoroutine = StartCoroutine(FadeGainCrt(FadeGain.FadeIn, 1f, fadeIn.Duration, fadeIn.Curve, waitWhilePaused: true, () => FadeInCoroutine = null));
		}

		/// <summary>
		/// Fades the given gain from its current value to <paramref name="targetGain"/>.
		/// </summary>
		internal IEnumerator FadeGainCrt(FadeGain gain, float targetGain, float fadeSeconds, AudioFadeCurve curve, bool waitWhilePaused, Action callbackOnFinish = null)
		{
			float startGain = GetGain(gain);
			float passedTime = 0f;

			while (passedTime < fadeSeconds) {
				float t = AudioVolumeUtils.EvaluateFadeCurve(curve, passedTime / fadeSeconds);
				SetGain(gain, Mathf.LerpUnclamped(startGain, targetGain, t));

				yield return null;

				if (!waitWhilePaused || !IsPaused) {
					passedTime += Time.unscaledDeltaTime;
				}
			}

			SetGain(gain, targetGain);

			callbackOnFinish?.Invoke();
		}

		private float GetGain(FadeGain gain) => gain switch {
			FadeGain.FadeIn => m_FadeInGain,
			FadeGain.Interruption => m_InterruptionGain,
			FadeGain.Limit => m_LimitGain,
			_ => throw new ArgumentOutOfRangeException(nameof(gain), gain, null),
		};

		private void SetGain(FadeGain gain, float value)
		{
			switch (gain) {
				case FadeGain.FadeIn: m_FadeInGain = value; break;
				case FadeGain.Interruption: m_InterruptionGain = value; break;
				case FadeGain.Limit: m_LimitGain = value; break;
				default: throw new ArgumentOutOfRangeException(nameof(gain), gain, null);
			}

			ApplyVolume();
		}

		private void ApplyVolume()
		{
			if (AudioSource) {
				AudioSource.volume = m_Volume * m_FadeInGain * m_InterruptionGain * m_LimitGain;
			}
		}

		#endregion
	}
}
