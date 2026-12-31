using DevLocker.Audio.Utils;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Audio;

namespace DevLocker.Audio
{
	/// <summary>
	/// Wraps around the AudioSource offering API improvements and simpler interface.
	/// Also supports fading in and out sounds when interrupted (Stop, Pause, UnPause).
	///
	/// Can play multiple sounds at the same time which results in multiple AudioSources used.
	/// </summary>
#if UNITY_6000_7_OR_NEWER
	[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
	[AddComponentMenu("Audio/Audio Player")]
	public class AudioPlayer : MonoBehaviour
	{
		public enum AudioSourcesPoolMode
		{
			PlayerObjectPool = 0,
			PlayerChildPool = 2,
			GlobalPool = 4,
		}

		/// <summary>
		/// Holds <see cref="AudioResource"/> and <see cref="AudioPlayerAsset"/> together so user can select any type of audioReference.
		/// Only one member should have a valid reference at all times.
		/// </summary>
		[Serializable]
		public struct AudioReferenceProperty
		{
			[SerializeField] private AudioResource m_AudioResource;
			[SerializeField] private AudioPlayerAsset m_AudioAsset;

			public AudioReferenceProperty(AudioResource resource) { m_AudioResource = resource; m_AudioAsset = null; }
			public AudioReferenceProperty(AudioPlayerAsset asset) { m_AudioAsset = asset; m_AudioResource = null; }

			public AudioResource AudioResource {
				get => m_AudioResource;
				set { m_AudioResource = value; m_AudioAsset = null; }
			}
			public AudioPlayerAsset AudioAsset {
				get => m_AudioAsset;
				set { m_AudioAsset = value; m_AudioResource = null; }
			}

			public bool HasValidReference => m_AudioResource != null || m_AudioAsset != null;

			// Officially only one reference should be filled, but editor and serialization may bypass this logic.
			// In that case prefer using the AudioResource as that is the one being displayed in the editor.
			public bool IsAmbiguous => m_AudioAsset && m_AudioResource;

			public bool OnValidate(object context)
			{
				if (IsAmbiguous) {
					Debug.LogWarning($"[Audio] {nameof(AudioReferenceProperty)} reference has both references set: \"{m_AudioResource}\" and \"{m_AudioAsset}\" for \"{context}\"", context as UnityEngine.Object);
					return false;
				}

				return true;
			}
		}

		public delegate void PlaybackEventHandler(AudioPlayback playback);
		public static event PlaybackEventHandler PlaybackStarted;
		public static event PlaybackEventHandler PlaybackPaused;
		public static event PlaybackEventHandler PlaybackUnpaused;
		public static event PlaybackEventHandler PlaybackStopped;

		/// <summary>
		/// A repeating sound was muted because it went over its limit, or can be heard again.
		/// Not raised if the sound was already muted when it started. See <see cref="AudioPlayback.IsMutedByLimit"/>.
		/// </summary>
		public static event PlaybackEventHandler PlaybackMutedByLimit;
		public static event PlaybackEventHandler PlaybackUnmutedByLimit;

		/// <summary>
		/// One player can manage many audio sources as it would create new a one every time a new sound is played while the old source is still playing.
		///
		/// Where should AudioSource components be created? If selected location is this object or a child one the sound would stop immediately on disabling or destroying the player.
		/// See <see cref="KeepPlayingWhenDisabledForGlobalPool"/> for the global pool.
		/// </summary>
		public AudioSourcesPoolMode SourcesPoolMode { get => m_SourcesPoolMode; set => m_SourcesPoolMode = value; }

		/// <summary>
		/// Used only with <see cref="AudioSourcesPoolMode.GlobalPool"/>. If set, a disabled (or inactive) player keeps playing its sounds, including the looping ones, and can start new ones.
		/// If not set, disabling the player stops the looping sounds and leaves the rest to finish on their own. Either way, this is what happens when the player gets destroyed.
		/// Changing it doesn't affect sounds already playing, except that clearing it releases them all the next time the player gets disabled.
		/// </summary>
		public bool KeepPlayingWhenDisabledForGlobalPool { get => m_KeepPlayingWhenDisabledForGlobalPool; set => m_KeepPlayingWhenDisabledForGlobalPool = value; }

		/// <summary>
		/// Gets or sets the used audio reference.
		/// If <see cref="AudioPlayerAsset"/> is used, it will override some of the player fields like repeat, output mixer, etc.
		///
		/// NOTE: Don't use from conductors!!! Use AudioPlayback.Play methods instead.
		/// </summary>
		public AudioReferenceProperty AudioReference {
			get => m_AudioReference;
			set {
				value.OnValidate(this);

				m_AudioReference = value;
			}
		}

		/// <summary>
		/// Output mixer to use. Will be overriden by <see cref="AudioPlayerAsset"/>.
		/// </summary>
		public AudioMixerGroup OutputMixer { get => m_OutputMixer; set => m_OutputMixer = value; }

		/// <summary>
		/// Template prefab to use. Will be overriden by <see cref="AudioPlayerAsset"/>.
		/// </summary>
		public AudioSource Template { get => m_Template; set => m_Template = value; }

		public bool Mute {
			get => m_Mute;
			set {
				m_Mute = value;

				foreach(var playback in m_ActivePlaybacks) {
					if (playback.AudioSource) {
						playback.AudioSource.mute = value;
					}
				}
			}
		}

		public bool PlayOnEnable { get => m_PlayOnEnable; set => m_PlayOnEnable = value; /* Handled by us. */ }

		/// <summary>
		/// Short-cut to see if audio is looping.
		/// </summary>
		public bool Loop {
			get => Repeat.IsRepeating;
			set {
				var repeatSettings = Repeat;
				repeatSettings.Mode = value ? AudioPlaybackSettings.RepeatMode.Loop : AudioPlaybackSettings.RepeatMode.Once;
				Repeat = repeatSettings;
			}
		}

		/// <summary>
		/// Repeat settings to use. Will be overriden by <see cref="AudioPlayerAsset"/>.
		/// </summary>
		public AudioPlaybackSettings.RepeatSettings Repeat { get => m_Repeat; set => m_Repeat = value; }

		/// <summary>
		/// Volume used when playing new sounds - will not affect already playing sounds.
		/// </summary>
		public float Volume { get => m_Volume; set => m_Volume = value; }

		/// <summary>
		/// Object used by <see cref="AudioCondition"/> as context.
		/// Works great with <see cref="Playback.DictionaryContext"/>, but you can have your custom implementation of <see cref="Playback.IValuesContainer"/>.
		/// </summary>
		[NonSerialized]
		public object ConductorsConditionContext;

		#region Conductor State Helpers

		/// <summary>
		/// Used by conductors to persist state per player between usages. For example: don't repeat last clip.
		/// Try to use unique key names.
		/// </summary>
		private Dictionary<AudioPlayback.ConductorStateKey, object> m_ConductorsStateStorage = new Dictionary<AudioPlayback.ConductorStateKey, object>();

		/// <summary>
		/// Get stored conductor state value (per player).
		/// Conductors should use <see cref="AudioPlayback.GetConductorStateValue{T}"/> instead.
		/// </summary>
		public T GetConductorStateValue<T>(AudioConductor conductor, UnityEngine.Object asset, string keyName, T defaultValue)
		{
			if (m_ConductorsStateStorage.TryGetValue(new AudioPlayback.ConductorStateKey(conductor, asset, keyName), out object objValue))
				return (T) objValue;

			return defaultValue;
		}

		/// <summary>
		/// Set conductor state value (per player).
		/// Conductors should use <see cref="AudioPlayback.SetConductorStateValue"/> instead.
		/// </summary>
		public void SetConductorStateValue(AudioConductor conductor, UnityEngine.Object asset, string keyName, object value)
		{
			m_ConductorsStateStorage[new AudioPlayback.ConductorStateKey(conductor, asset, keyName)] = value;
		}

		/// <summary>
		/// Set all conductor state values of given type that are saved on this player.
		/// </summary>
		public void SetConductorStateValueForType(Type conductorType, UnityEngine.Object asset, string keyName, object value)
		{
			string assetName = asset ? asset.name : null;
			ulong assetId = asset ? AudioPlayback.ConductorStateKey.GetId(asset) : 0;

			var matchedKeys = new List<AudioPlayback.ConductorStateKey>();

			foreach (var conductorKey in m_ConductorsStateStorage.Keys) {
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
				m_ConductorsStateStorage[key] = value;
			}
		}

		#endregion

		/// <summary>
		/// Index of the gamepad output to use. -1 means normal speakers output instead of gamepad. Valid slots are 0-3.
		/// This is used only for platforms that support gamepad audio output (like Playstation).
		/// For more info check the <see cref="AudioSource.PlayOnGamepad(int)"/> and <see cref="AudioSource.DisableGamepadOutput()"/>
		/// </summary>
		[NonSerialized]
		public int GamepadOutputIndex = -1;

		public float LastPlayTimeUnscaled { get; private set; }

		public IReadOnlyList<AudioPlayback> ActivePlaybacks => m_ActivePlaybacks.AsReadOnly();

		public static IReadOnlyList<AudioPlayer> ActivePlayers => s_ActivePlayers.AsReadOnly();

		[SerializeField]
		[Tooltip("Each sound that overlaps an already playing one gets its own AudioSource. Sources are reused once they finish.\n\n" +
			"Where to create these AudioSources:\n" +
			"- " + nameof(AudioSourcesPoolMode.PlayerObjectPool) + ": on this object\n" +
			"- " + nameof(AudioSourcesPoolMode.PlayerChildPool) + ": on a child shared object\n" +
			"- " + nameof(AudioSourcesPoolMode.GlobalPool) + ": on a global pool object per source\n\n" +
			"Sounds on this object or a child stop as soon as it's disabled or destroyed. Use the global pool to let them finish (looping sounds are still stopped on destroy).\n" +
			"If your template prefab has audio filters attached you must use " + nameof(AudioSourcesPoolMode.GlobalPool) + " as it offers one object per source.")]
		private AudioSourcesPoolMode m_SourcesPoolMode;

		[SerializeField]
		[Tooltip("Keep playing all sounds, including looping ones, while this player is disabled or inactive. It can also start new sounds then.\n\n" +
			"If not set, disabling the player stops the looping sounds, lets the rest finish and no new sounds can be played.\n\n" +
			"Destroying the player always stops the looping sounds.")]
		private bool m_KeepPlayingWhenDisabledForGlobalPool = true;

		[SerializeField]
		[Tooltip("Audio reference to play - standard Unity audio asset or customizable Audio Player Asset.")]
		private AudioReferenceProperty m_AudioReference;


		[SerializeField]
		[Tooltip("Mixer group to output to.\n\nOverridden by the audio asset's mixer. If empty, uses the template's mixer.")]
		private AudioMixerGroup m_OutputMixer;

		[SerializeField]
		[Tooltip("AudioSource (prefab or scene object) whose settings are copied to the playing source. Overrides the player's template.\nYou can have audio filter components attached too, but the player must use " + nameof(AudioSourcesPoolMode.GlobalPool) + " as pool mode!")]
		private AudioSource m_Template;

		[SerializeField]
		[Tooltip("Mute all sounds from this player.")]
		private bool m_Mute = false;

		[SerializeField]
		[Tooltip("Play automatically every time this component is enabled?")]
		private bool m_PlayOnEnable = true;

		[SerializeField]
		[Tooltip("How the sound repeats. Loop With Interval adds seconds of silence after each play.\n\nOverridden when an audio asset is played.")]
		private AudioPlaybackSettings.RepeatSettings m_Repeat;

		[Tooltip("Fade when sounds are stopped, paused or unpaused: seconds and the shape of the fade. 0 means instant.")]
		public AudioPlaybackSettings.FadeSettings InterruptionFade = new AudioPlaybackSettings.FadeSettings(0.2f);

		[Range(0f, 1f)]
		[SerializeField]
		[Tooltip("Volume for newly started sounds. Doesn't affect sounds already playing.")]
		private float m_Volume = 1f;

		private static readonly List<AudioPlayer> s_ActivePlayers = new List<AudioPlayer>();

		// Disabled, but still playing. The global pool updates it instead of Unity.
		private bool m_IsUpdatedByGlobalPool;

		private List<AudioPlayback> m_ActivePlaybacks = new List<AudioPlayback>();
		private Queue<AudioSource> m_AudioSourcesPool = new Queue<AudioSource>();
		private Dictionary<AudioSource, AudioSource> m_LastTemplatesUsed = new Dictionary<AudioSource, AudioSource>();  // Only for m_AudioSourcesPool sources.
		private static readonly Dictionary<Type, bool> s_IsFilterType = new Dictionary<Type, bool>() {
			{typeof(Transform), false },
			{typeof(AudioPlayback.GlobalAudioCoroutinesRunner), false },
			{typeof(AudioSource), false },
			{typeof(AudioChorusFilter), true },
			{typeof(AudioDistortionFilter), true },
			{typeof(AudioEchoFilter), true },
			{typeof(AudioHighPassFilter), true },
			{typeof(AudioLowPassFilter), true },
			{typeof(AudioReverbFilter), true },
		};
		private const string ChildPoolContainerName = "__AudioPlayerPool__";

		// Can't have global 3D object and reuse it as moving it will affect all the currently played sounds as well.
		private static AudioPlayer s_Quick2DPlayer;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ClearStaticsCache()
		{
			s_Quick2DPlayer = null;

			s_ActivePlayers.Clear();
			//s_IsCustomFilterType.Clear(); // No need.
		}

		protected virtual void OnEnable()
		{
			if (m_IsUpdatedByGlobalPool) {
				// Kept playing while disabled, so it is still in the active players.
				StopUpdateByGlobalPool();
			} else {
				s_ActivePlayers.Add(this);
			}

			// The loop may have kept playing while disabled - don't start a second one on top of it.
			if (PlayOnEnable && AudioReference.HasValidReference && !IsAudioReferenceLooping()) {
				Play();
			}
		}

		protected virtual void OnDisable()
		{
			// Also called on destroy - the sounds kept here will be released by OnDestroy() right after.
			if (CanPlayWhenDisabled && m_ActivePlaybacks.Count > 0 && AudioSourcesGlobalPool.Instance != null) {

				// Started with other pool settings, so they can't continue without the player.
				foreach (var playback in m_ActivePlaybacks.Where(p => !p.CanPlayWhenDisabled).ToList()) {
					ReleaseAudioPlayback(playback, stopSource: playback.AudioSource && playback.AudioSource.loop);
				}

				if (m_ActivePlaybacks.Count > 0) {
					StartUpdateByGlobalPool();
					return;
				}
			}

			StopUpdateByGlobalPool();
			s_ActivePlayers.Remove(this);

			ReleaseAllPlaybacks();
		}

		/// <summary>
		/// Let go of all sounds because the player is disabled or destroyed.
		/// </summary>
		private void ReleaseAllPlaybacks()
		{
			while (m_ActivePlaybacks.Count > 0) {
				// Keep playing the source in case it is in the global pool, allowing it to finish.
				// If source is on this object or a child it will stop automatically anyway.
				// If source is looping - always stop, or it will play forever.
				var playback = m_ActivePlaybacks.Last();
				ReleaseAudioPlayback(playback, stopSource: playback.AudioSource && playback.AudioSource.loop);
			}

			m_LastTemplatesUsed.Clear();
		}

		protected virtual void OnDestroy()
		{
			// Sounds may have been kept by OnDisable().
			StopUpdateByGlobalPool();
			s_ActivePlayers.Remove(this);

			ReleaseAllPlaybacks();

			// In case player is destroyed (but not the object) clean up the local sources pool.
			foreach(var source in m_AudioSourcesPool) {
				if (source && source.gameObject == gameObject) {
					GameObject.Destroy(source);
				}
			}

			var childContainer = transform.Find(ChildPoolContainerName);
			if (childContainer) {
				GameObject.Destroy(childContainer.gameObject);
			}

			m_AudioSourcesPool.Clear();
		}

		protected virtual void OnValidate()
		{
#if UNITY_EDITOR
			AudioReference.OnValidate(this);

			InterruptionFade.OnValidate(this);

			m_Repeat.OnValidate(this);

			if (Application.isPlaying) {
				foreach(var playback in m_ActivePlaybacks) {
					if (playback.AudioSource) {
						if (playback.AudioSource.mute != m_Mute) {
							playback.AudioSource.mute = m_Mute;
						}
					}
				}
			}
#endif
		}

		public bool IsPlaying => m_ActivePlaybacks.Count > 0;
		public bool IsPaused { get; private set; }
		
		/// <summary>
		/// Is the current <see cref="AudioReference"/> already playing in a loop?
		/// </summary>
		private bool IsAudioReferenceLooping()
		{
			foreach (var playback in m_ActivePlaybacks) {
				if (!playback.IsPlaying || playback.IsStopping || !playback.IsLooping)
					continue;

				bool isSameAudio = m_AudioReference.AudioAsset != null
					? playback.ConductorAsset == m_AudioReference.AudioAsset
					: !playback.IsUsingConductors && playback.AudioSource.resource == m_AudioReference.AudioResource;

				if (isSameAudio)
					return true;
			}

			return false;
		}

		/// <summary>
		/// Easy way to wait for player to finish playing in your coroutines.
		/// </summary>
		public IEnumerator WaitUntilFinished()
		{
			while (IsPlaying)
				yield return null;
		}

		[ContextMenu("Play")]
		public void Play()
		{
			// Void return so Unity UI events can call this method.
			PlayImpl(m_AudioReference, 0f);
		}

		public void PlayDelayed(float delaySeconds)
		{
			// Void return so Unity UI events can call this method.
			PlayImpl(m_AudioReference, delaySeconds);
		}

		/// <summary>
		/// Can be used for animation event to play given <see cref="AudioReferenceProperty"/>.
		/// </summary>
		public void PlayClip(AudioResource clip)
		{
			// Void return so Unity UI events can call this method.
			PlayImpl(new AudioReferenceProperty(clip), 0f);
		}
		
		/// <summary>
		/// Play given clip with specified settings.
		/// </summary>
		/// <param name="volumeDB">Decibels in range [-80, 0]</param>
		public AudioPlayback PlayClip(AudioClip clip, AudioPlaybackSettings settings, float volumeDB = 0.0f)
		{
			var conductor = new Playback.PlayAudioConductor();
			conductor.AudioClip.Clip = clip;
			conductor.AudioClip.VolumeDB = volumeDB;

			return PlayConductor(settings, conductor, clip);
		}

		/// <summary>
		/// Can be used for animation event to play given <see cref="AudioReferenceProperty"/>.
		/// </summary>
		public void PlayAsset(AudioPlayerAsset asset)
		{
			// Void return so Unity UI events can call this method.
			PlayImpl(new AudioReferenceProperty(asset), 0f);
		}


		public AudioPlayback PlayAudioReference(AudioReferenceProperty audioReference, float delay = 0f)
		{
			audioReference.OnValidate(this);

			return PlayImpl(audioReference, delay);
		}

		/// <summary>
		/// Play a conductor directly. Providing asset is preferable but optional.
		/// Useful if you keep conductors in your own assets and pick the conductor yourself (no conditions are checked).
		/// Uses only the provided <paramref name="settings"/> - player's template, output mixer and repeat settings are NOT used.
		/// </summary>
		public AudioPlayback PlayConductor(AudioPlaybackSettings settings, AudioConductor conductor, UnityEngine.Object conductorAsset)
		{
			if (conductor == null)
				throw new ArgumentNullException(nameof(conductor));

			ConductorEntry[] conductors = new []{
				new ConductorEntry(){
					Conductor = conductor,
					Conditions = Array.Empty<AudioCondition>(),
				}
			};

			return PlayConductorImpl(settings, conductors, conductorAsset);
		}

		/// <summary>
		/// Play a list of conditional conductors, like an <see cref="AudioPlayerAsset"/> does: the first entry whose conditions pass is played.
		/// Useful if you keep conductors in your own assets. Providing <paramref name="conductorAsset"/> is preferable but optional (used for logs and "same asset" checks).
		/// Uses only the provided <paramref name="settings"/> - player's template, output mixer and repeat settings are NOT used.
		/// </summary>
		public AudioPlayback PlayConductor(AudioPlaybackSettings settings, ConductorEntry[] conductors, UnityEngine.Object conductorAsset)
		{
			if (conductors == null)
				throw new ArgumentNullException(nameof(conductors));

			return PlayConductorImpl(settings, conductors, conductorAsset);
		}

		private bool CanPlayWhenDisabled => m_SourcesPoolMode == AudioSourcesPoolMode.GlobalPool && m_KeepPlayingWhenDisabledForGlobalPool;

		// Not isActiveAndEnabled, as it is still false if played by another Awake() before our OnEnable().
		private bool IsEnabledInHierarchy => enabled && gameObject.activeInHierarchy;

		/// <summary>
		/// A disabled player doesn't update, so it would never release the sound, unless the global pool takes over.
		/// </summary>
		private bool CanPlay()
		{
			if (IsEnabledInHierarchy || CanPlayWhenDisabled)
				return true;

			Debug.LogWarning($"[Audio] Can't play on \"{name}\", because the player is disabled or inactive. " +
				$"Enable it, or use {nameof(AudioSourcesPoolMode.GlobalPool)} with {nameof(KeepPlayingWhenDisabledForGlobalPool)}.", this);
			return false;
		}

		protected virtual AudioPlayback PlayImpl(AudioReferenceProperty audioReference, float delay)
		{
			if (!CanPlay())
				return null;

			if (IsPaused) {
				UnPause();
			}

			var playback = AcquireAudioPlayback();

			// Something went wrong, abort. Probably editor is quitting.
			if (playback == null)
				return null;

			if (audioReference.AudioAsset != null) {
				var asset = audioReference.AudioAsset;
				var settings = asset.Settings;
				settings.Delay += delay;

				var conductorCoroutine = playback.StartCoroutine(StartConductorsPlayback(settings, asset.Conductors, asset, playback));

				// We can get the coroutine after running it initially, but it may already have finished.
				if (!playback.HasConductorFinished) {
					playback.ConductorCoroutine = conductorCoroutine;
				}
			} else {
				StartResourcePlayback(audioReference.AudioResource, delay, playback);
			}

			// If AudioSource is missing playback got released immediately, which means it didn't actually play.
			if (!playback.WasCancelled && playback.AudioSource != null) {
				LastPlayTimeUnscaled = Time.unscaledTime;
				PlaybackStarted?.Invoke(playback);
			}

			return playback;
		}

		protected virtual AudioPlayback PlayConductorImpl(AudioPlaybackSettings settings, ConductorEntry[] conductors, UnityEngine.Object conductorAsset)
		{
			if (!CanPlay())
				return null;

			if (IsPaused) {
				UnPause();
			}

			var playback = AcquireAudioPlayback();

			// Something went wrong, abort. Probably editor is quitting.
			if (playback == null)
				return null;

			var conductorCoroutine = playback.StartCoroutine(StartConductorsPlayback(settings, conductors, conductorAsset, playback));

			// We can get the coroutine after running it initially, but it may already have finished.
			if (!playback.HasConductorFinished) {
				playback.ConductorCoroutine = conductorCoroutine;
			}

			// If AudioSource is missing playback got released immediately, which means it didn't actually play.
			if (!playback.WasCancelled && playback.AudioSource != null) {
				LastPlayTimeUnscaled = Time.unscaledTime;
				PlaybackStarted?.Invoke(playback);
			}

			return playback;
		}

		/// <summary>
		/// Stop all currently playing sounds. If <see cref="InterruptionFade"/> is used, will fade the sound first, then stop it.
		/// </summary>
		[ContextMenu("Stop")]
		public void Stop()
		{
			Stop(InterruptionFade);
		}

		/// <summary>
		/// Stop all currently playing sounds with a linear fade out.
		/// </summary>
		public void Stop(float fadeOut)
		{
			Stop(new AudioPlaybackSettings.FadeSettings(fadeOut));
		}

		/// <summary>
		/// Stop all currently playing sounds. If <paramref name="fadeOut"/> is used, will fade the sound first, then stop it.
		/// </summary>
		public virtual void Stop(AudioPlaybackSettings.FadeSettings fadeOut)
		{
			IsPaused = false;

			if (fadeOut.IsUsed) {

				foreach(var playback in m_ActivePlaybacks.ToList()) {
					if (playback.IsPlaying && playback.StopFadeCoroutine == null) {
						playback.StopConductorCoroutine();
						playback.HasConductorFinished = true;

						// If fading to stop replaces fading to pause.
						playback.StopPauseFadeCoroutine();
						playback.StopFadeInCoroutine();
						playback.StopLimitFadeCoroutine();

						// If still playing, try fading it out.
						if (playback.IsPlaying) {
							var callbackState = playback;    // Closure capture for the callback.
							playback.StopFadeCoroutine = playback.StartCoroutine(playback.FadeGainCrt(AudioPlayback.FadeGain.Interruption, 0f, fadeOut.Duration, fadeOut.Curve, waitWhilePaused: false, () => {
								ReleaseAudioPlayback(callbackState);
							}));

							PlaybackStopped?.Invoke(playback);
						}
						// Else - it wasn't playing and it will be released up on update.

						AudioLimiter.Leave(playback);
					}
				}

			} else {

				while (m_ActivePlaybacks.Count > 0) {

					// Before actually releasing the playback, so it can be used by the event.
					PlaybackStopped?.Invoke(m_ActivePlaybacks.Last());

					ReleaseAudioPlayback(m_ActivePlaybacks.Last());
				}
			}
		}

		/// <summary>
		/// Stop specific playback. If <see cref="InterruptionFade"/> is used, will fade the sound first, then stop it.
		/// </summary>
		public virtual void Stop(AudioPlayback playback) => Stop(playback, InterruptionFade);

		/// <summary>
		/// Stop specific playback. If <paramref name="fadeOut"/> is used, will fade the sound first, then stop it.
		/// </summary>
		public virtual void Stop(AudioPlayback playback, AudioPlaybackSettings.FadeSettings fadeOut)
		{
			// Not one of ours or it already finished.
			if (!m_ActivePlaybacks.Contains(playback))
				return;

			if (fadeOut.IsUsed && !IsPaused) {

				if (playback.IsPlaying && playback.StopFadeCoroutine == null) {
					playback.StopConductorCoroutine();
					playback.HasConductorFinished = true;

					// If fading to stop replaces fading to pause.
					playback.StopPauseFadeCoroutine();
					playback.StopFadeInCoroutine();
					playback.StopLimitFadeCoroutine();

					// If still playing, try fading it out.
					if (playback.IsPlaying) {
						var callbackState = playback;    // Closure capture for the callback.
						playback.StopFadeCoroutine = playback.StartCoroutine(playback.FadeGainCrt(AudioPlayback.FadeGain.Interruption, 0f, fadeOut.Duration, fadeOut.Curve, waitWhilePaused: false, () => {
							ReleaseAudioPlayback(callbackState);
						}));

						PlaybackStopped?.Invoke(playback);
					}
					// Else - it wasn't playing and it will be released up on update.

					AudioLimiter.Leave(playback);
				}

			} else {

				// Before actually releasing the playback, so it can be used by the event.
				PlaybackStopped?.Invoke(playback);

				ReleaseAudioPlayback(playback);
			}
		}

		[ContextMenu("Pause")]
		public virtual void Pause()
		{
			if (IsPaused)
				return;

			IsPaused = true;

			if (InterruptionFade.IsUsed) {

				foreach (var playback in m_ActivePlaybacks) {
					if (playback.IsPlaying && playback.StopFadeCoroutine == null) {

						// Stop any previous pause sequence.
						playback.StopPauseFadeCoroutine();

						var callbackState = playback;    // Closure capture for the callback.
						playback.PauseFadeCoroutine = playback.StartCoroutine(playback.FadeGainCrt(AudioPlayback.FadeGain.Interruption, 0f, InterruptionFade.Duration, InterruptionFade.Curve, waitWhilePaused: false, () => {
							callbackState.AudioSource.Pause();
						}));

						PlaybackPaused?.Invoke(playback);
					}
				}

			} else {

				// Audio assets keep going and wait for the player to get unpaused.
				foreach (var playback in m_ActivePlaybacks) {
					if (playback.AudioSource) {
						playback.AudioSource.Pause();

						PlaybackPaused?.Invoke(playback);
					}
				}
			}
		}

		[ContextMenu("UnPause")]
		public virtual void UnPause()
		{
			if (!IsPaused)
				return;

			IsPaused = false;

			if (InterruptionFade.IsUsed) {
				foreach (var playback in m_ActivePlaybacks) {
					if (playback.AudioSource && playback.StopFadeCoroutine == null) {

						// Stop any previous pause sequence.
						playback.StopPauseFadeCoroutine();

						playback.AudioSource.UnPause();
						playback.PauseFadeCoroutine = playback.StartCoroutine(playback.FadeGainCrt(AudioPlayback.FadeGain.Interruption, 1f, InterruptionFade.Duration, InterruptionFade.Curve, waitWhilePaused: false));

						PlaybackUnpaused?.Invoke(playback);
					}
				}

			} else {

				// Audio assets keep updating while paused.
				foreach (var playback in m_ActivePlaybacks) {
					if (playback.AudioSource) {
						playback.AudioSource.UnPause();

						PlaybackUnpaused?.Invoke(playback);
					}
				}
			}
		}

		/// <summary>
		/// Destroy the component + audio source OR the whole game object.
		/// If <see cref="InterruptionFade"/> is used, will fade the sound first, then destroy it.
		/// </summary>
		public virtual void DestroyPlayer(bool destroyGameObject)
		{
			Action destroyAction = () => {
				if (destroyGameObject) {
					GameObject.Destroy(gameObject);
				} else {
					GameObject.Destroy(this);
				}
			};

			if (InterruptionFade.IsUsed) {

				bool anyFades = false;

				// Copy, as freeing a slot in a limit may stop another sound.
				foreach (var playback in m_ActivePlaybacks.ToList()) {

					if (playback.IsPlaying) {
						playback.StopConductorCoroutine();
						playback.HasConductorFinished = true;

						// If fading to stop replaces fading to pause.
						playback.StopPauseFadeCoroutine();
						playback.StopFadeInCoroutine();
						playback.StopLimitFadeCoroutine();

						bool wasStopping = playback.StopFadeCoroutine != null;
						// Overrides any Stop() fading out.
						playback.StopStopFadeCoroutine();

						// If still playing, try fading it out.
						if (playback.IsPlaying && !playback.IsPaused) {
							var callbackState = playback;    // Closure capture for the callback.
							playback.StopFadeCoroutine = playback.StartCoroutine(playback.FadeGainCrt(AudioPlayback.FadeGain.Interruption, 0f, InterruptionFade.Duration, InterruptionFade.Curve, waitWhilePaused: false, () => {
								ReleaseAudioPlayback(callbackState);

								// Last one released, destroy the player. Child sources will be destroyed automatically, but global pool sources will be returned.
								if (m_ActivePlaybacks.Count == 0) {
									destroyAction();
								}
							}));

							anyFades = true;
							if (!wasStopping) {
								PlaybackStopped?.Invoke(playback);
							}

						}

						AudioLimiter.Leave(playback);
					}
				}

				if (!anyFades) {
					destroyAction();
				}

			} else {

				while (m_ActivePlaybacks.Count > 0) {
					PlaybackStopped?.Invoke(m_ActivePlaybacks.Last());

					ReleaseAudioPlayback(m_ActivePlaybacks.Last());
				}

				destroyAction();
			}
		}

		public void DestroyWhenFinished(bool destroyGameObject)
		{
			IEnumerator DestroyWhenFinishedPlaying()
			{
				while (IsPlaying)
					yield return null;

				// Already destroyed by someone else.
				if (this == null)
					yield break;

				if (destroyGameObject) {
					GameObject.Destroy(gameObject);
				} else {
					GameObject.Destroy(this);
				}
			}

			// If it can play while disabled, the coroutine has to survive that as well.
			MonoBehaviour coroutineRunner = CanPlayWhenDisabled ? AudioSourcesGlobalPool.Instance : this;

			// Pool is gone if quitting.
			if (coroutineRunner) {
				coroutineRunner.StartCoroutine(DestroyWhenFinishedPlaying());
			}
		}

		#region Quick Play Static Helpers

		/// <summary>
		/// Play audio quickly as 2D sound from code on specified object (will automatically create player on it).
		/// If no game object is specified a default one will be used.
		/// If you want to control the player, set the player yourself.
		/// </summary>
		public static AudioPlayback Play2DAudio(AudioClip clip, GameObject gameObject = null)
			=> Play2DAudio(new AudioReferenceProperty(clip), gameObject);

		/// <summary>
		/// Play audio quickly as 2D sound from code on specified object (will automatically create player on it).
		/// If no game object is specified a default one will be used.
		/// If you want to control the player, set the player yourself.
		/// </summary>
		public static AudioPlayback Play2DAudio(AudioPlayerAsset asset, GameObject gameObject = null)
			=> Play2DAudio(new AudioReferenceProperty(asset), gameObject);

		/// <summary>
		/// Play audio quickly as 2D sound from code on specified object (will automatically create player on it).
		/// If no game object is specified a default one will be used.
		/// If you want to control the player, set the player yourself.
		/// </summary>
		public static AudioPlayback Play2DAudio(AudioReferenceProperty audioReference, GameObject gameObject = null)
		{
			AudioPlayer player;
			bool setAsDefaultPlayer = false;

			if (gameObject == null) {
				if (s_Quick2DPlayer == null) {
					gameObject = new GameObject("2D Audio Player");
					setAsDefaultPlayer = true;
				}

				player = s_Quick2DPlayer;
			} else {
				player = gameObject.GetComponent<AudioPlayer>();
			}

			if (player == null) {
				player = gameObject.AddComponent<AudioPlayer>();
				player.PlayOnEnable = false;

				// This is not needed as audio sources by default are 2D.
				//var templateSource = player.gameObject.AddComponent<AudioSource>();
				//templateSource.spatialBlend = 0;
				//
				//player.Template = templateSource;

				if (setAsDefaultPlayer) {
					s_Quick2DPlayer = player;
				}
			}

			return player.PlayAudioReference(audioReference);
		}

		/// <summary>
		/// Play audio quickly as 3D sound from code on specified object (will automatically create player on it).
		/// Provide template to specify the spatial blend curve (or leave empty for the defaults).
		/// If you want to control the player, set the player yourself.
		/// </summary>
		public static AudioPlayback Play3DAudio(AudioClip clip, GameObject gameObject, AudioSource template = null)
			=> Play3DAudio(new AudioReferenceProperty(clip), gameObject, template);

		/// <summary>
		/// Play audio quickly as 3D sound from code on specified object (will automatically create player on it).
		/// Provide template to specify the spatial blend curve (or leave empty for the defaults).
		/// If you want to control the player, set the player yourself.
		/// </summary>
		public static AudioPlayback Play3DAudio(AudioPlayerAsset asset, GameObject gameObject, AudioSource template = null)
			=> Play3DAudio(new AudioReferenceProperty(asset), gameObject, template);

		/// <summary>
		/// Play audio reference quickly as 3D sound from code on specified object (will automatically create player on it).
		/// Provide template to specify the spatial blend curve (or leave empty for the defaults).
		/// If you want to control the player, set the player yourself.
		/// </summary>
		public static AudioPlayback Play3DAudio(AudioReferenceProperty audioReference, GameObject gameObject, AudioSource template = null)
		{
			AudioPlayer player = gameObject.GetComponent<AudioPlayer>();

			if (player == null) {
				player = gameObject.AddComponent<AudioPlayer>();
				player.PlayOnEnable = false;

				if (template == null) {
					var templateSource = player.gameObject.AddComponent<AudioSource>();
					templateSource.spatialBlend = 1;

					player.Template = templateSource;
				} else {
					player.Template = template;
				}
			}

			return player.PlayAudioReference(audioReference);
		}

		/// <summary>
		/// Play audio quickly as 3D sound from code on specified position (will create a temporary player on that position).
		/// Provide template to specify the spatial blend curve (or leave empty for the defaults).
		/// If you want to control the player, set the player yourself.
		/// </summary>
		public static AudioPlayback Play3DAudio(AudioClip clip, Vector3 position, AudioSource template = null)
			=> Play3DAudio(new AudioReferenceProperty(clip), position, template);

		/// <summary>
		/// Play audio quickly as 3D sound from code on specified position (will create a temporary player on that position).
		/// Provide template to specify the spatial blend curve (or leave empty for the defaults).
		/// If you want to control the player, set the player yourself.
		/// </summary>
		public static AudioPlayback Play3DAudio(AudioPlayerAsset asset, Vector3 position, AudioSource template = null)
			=> Play3DAudio(new AudioReferenceProperty(asset), position, template);

		/// <summary>
		/// Play audio quickly as 3D sound from code on specified position (will create a temporary player on that position).
		/// Provide template to specify the spatial blend curve (or leave empty for the defaults).
		/// If you want to control the player, set the player yourself.
		/// </summary>
		public static AudioPlayback Play3DAudio(AudioReferenceProperty audioReference, Vector3 position, AudioSource template = null)
		{
			// Can't have global 3D object and reuse it as moving it will affect all the currently played sounds as well.
			AudioPlayer player = new GameObject("One Shot 3D Audio").AddComponent<AudioPlayer>();
			player.gameObject.hideFlags = HideFlags.HideInHierarchy;
			player.transform.position = position;
			player.PlayOnEnable = false;

			if (template == null) {
				var templateSource = player.gameObject.AddComponent<AudioSource>();
				templateSource.spatialBlend = 1;

				player.Template = templateSource;
			} else {
				player.Template = template;
			}

			var playback = player.PlayAudioReference(audioReference);

			player.DestroyWhenFinished(destroyGameObject: true);

			return playback;
		}

		#endregion

		#region Stop (Interrupt) Helpers

		/// <summary>
		/// Stop all active playbacks except the one provided.
		/// If <paramref name="fadeOut"/> is used, will fade the sounds first, then stop them.
		/// </summary>
		public virtual void StopAllExcept(AudioPlayback keptPlayback, AudioPlaybackSettings.FadeSettings fadeOut = default)
		{
			for (int i = m_ActivePlaybacks.Count - 1; i >= 0; i--) {
				// Event handlers may have stopped other playbacks, shrinking the list.
				if (i >= m_ActivePlaybacks.Count)
					continue;

				var playback = m_ActivePlaybacks[i];
				if (playback != keptPlayback) {
					StopInterruptedPlayback(playback, fadeOut);
				}
			}
		}

		/// <summary>
		/// Stop all active playbacks for all players except the one provided.
		/// If <paramref name="fadeOut"/> is used, will fade the sounds first, then stop them.
		/// </summary>
		public static void StopAllPlayersExcept(AudioPlayback keptPlayback, AudioPlaybackSettings.FadeSettings fadeOut = default)
		{
			// Iterate backwards by index - event handlers may enable / disable players, modifying the list.
			for (int i = s_ActivePlayers.Count - 1; i >= 0; i--) {
				if (i >= s_ActivePlayers.Count)
					continue;

				s_ActivePlayers[i].StopAllExcept(keptPlayback, fadeOut);
			}
		}

		/// <summary>
		/// Stop all active playbacks that use conductor coming from given asset (or its aliases, see <see cref="AudioPlayback.IConductorAssetAliases"/>).
		/// If <paramref name="fadeOut"/> is used, will fade the sounds first, then stop them.
		/// </summary>
		public virtual void StopAllFromConductorAsset(UnityEngine.Object conductorAsset, AudioPlayback excludePlayback = null, AudioPlaybackSettings.FadeSettings fadeOut = default)
		{
			for (int i = m_ActivePlaybacks.Count - 1; i >= 0; i--) {
				// Event handlers may have stopped other playbacks, shrinking the list.
				if (i >= m_ActivePlaybacks.Count)
					continue;

				var playback = m_ActivePlaybacks[i];
				if (excludePlayback != playback && playback.IsFromConductorAsset(conductorAsset)) {
					StopInterruptedPlayback(playback, fadeOut);
				}
			}
		}

		/// <summary>
		/// Stop all active playbacks for all players that use conductor coming from given asset (or its aliases, see <see cref="AudioPlayback.IConductorAssetAliases"/>).
		/// If <paramref name="fadeOut"/> is used, will fade the sounds first, then stop them.
		/// </summary>
		public static void StopAllPlayersFromConductorAsset(UnityEngine.Object conductorAsset, AudioPlayback excludePlayback = null, AudioPlaybackSettings.FadeSettings fadeOut = default)
		{
			// Iterate backwards by index - event handlers may enable / disable players, modifying the list.
			for (int i = s_ActivePlayers.Count - 1; i >= 0; i--) {
				if (i >= s_ActivePlayers.Count)
					continue;

				s_ActivePlayers[i].StopAllFromConductorAsset(conductorAsset, excludePlayback, fadeOut);
			}
		}

		/// <summary>
		/// Stop all active playbacks that associate with any of the given tags.
		/// If <paramref name="fadeOut"/> is used, will fade the sounds first, then stop them.
		/// </summary>
		public virtual void StopAllWithAnyTag(AudioTag[] tags, AudioPlayback excludePlayback = null, AudioPlaybackSettings.FadeSettings fadeOut = default)
		{
			if (tags.Length == 0)
				return;

			for (int i = m_ActivePlaybacks.Count - 1; i >= 0; i--) {
				// Event handlers may have stopped other playbacks, shrinking the list.
				if (i >= m_ActivePlaybacks.Count)
					continue;

				var playback = m_ActivePlaybacks[i];
				if (excludePlayback != playback && HasAnyTag(playback, tags)) {
					StopInterruptedPlayback(playback, fadeOut);
				}
			}
		}

		/// <summary>
		/// Stop all active playbacks for all players that associate with any of the given tags.
		/// If <paramref name="fadeOut"/> is used, will fade the sounds first, then stop them.
		/// </summary>
		public static void StopAllPlayersWithAnyTag(AudioTag[] tags, AudioPlayback excludePlayback = null, AudioPlaybackSettings.FadeSettings fadeOut = default)
		{
			if (tags.Length == 0)
				return;

			// Iterate backwards by index - event handlers may enable / disable players, modifying the list.
			for (int i = s_ActivePlayers.Count - 1; i >= 0; i--) {
				if (i >= s_ActivePlayers.Count)
					continue;

				s_ActivePlayers[i].StopAllWithAnyTag(tags, excludePlayback, fadeOut);
			}
		}
		
		/// <summary>
		/// Stop all active playbacks that use a conductor coming from any of the given assets (or their aliases, see <see cref="AudioPlayback.IConductorAssetAliases"/>).
		/// If <paramref name="fadeOut"/> is used, will fade the sounds first, then stop them.
		/// </summary>
		public virtual void StopAllFromAnyConductorAsset(UnityEngine.Object[] assets, AudioPlayback excludePlayback = null, AudioPlaybackSettings.FadeSettings fadeOut = default)
		{
			if (assets.Length == 0)
				return;

			for (int i = m_ActivePlaybacks.Count - 1; i >= 0; i--) {
				// Event handlers may have stopped other playbacks, shrinking the list.
				if (i >= m_ActivePlaybacks.Count)
					continue;

				var playback = m_ActivePlaybacks[i];
				if (excludePlayback != playback && playback.IsFromAnyConductorAsset(assets)) {
					StopInterruptedPlayback(playback, fadeOut);
				}
			}
		}

		/// <summary>
		/// Stop all active playbacks for all players that use a conductor coming from any of the given assets (or their aliases, see <see cref="AudioPlayback.IConductorAssetAliases"/>).
		/// If <paramref name="fadeOut"/> is used, will fade the sounds first, then stop them.
		/// </summary>
		public static void StopAllPlayersFromAnyConductorAsset(UnityEngine.Object[] assets, AudioPlayback excludePlayback = null, AudioPlaybackSettings.FadeSettings fadeOut = default)
		{
			if (assets.Length == 0)
				return;

			// Iterate backwards by index - event handlers may enable / disable players, modifying the list.
			for (int i = s_ActivePlayers.Count - 1; i >= 0; i--) {
				if (i >= s_ActivePlayers.Count)
					continue;

				s_ActivePlayers[i].StopAllFromAnyConductorAsset(assets, excludePlayback, fadeOut);
			}
		}

		/// <summary>
		/// Stop all active playbacks that output to any of the given mixer groups or their child groups.
		/// If <paramref name="fadeOut"/> is used, will fade the sounds first, then stop them.
		/// </summary>
		public virtual void StopAllWithAnyOutputMixer(IEnumerable<AudioMixerGroup> outputMixerParents, AudioPlayback excludePlayback = null, AudioPlaybackSettings.FadeSettings fadeOut = default)
		{
			StopAllWithOutputMixerGroupsImpl(AudioPlayerUtils.GetMixerGroupsWithChildren(outputMixerParents).ToArray(), excludePlayback, fadeOut);
		}

		/// <summary>
		/// Stop all active playbacks for all players that output to any of the given mixer groups or their child groups.
		/// If <paramref name="fadeOut"/> is used, will fade the sounds first, then stop them.
		/// </summary>
		public static void StopAllPlayersWithAnyOutputMixer(IEnumerable<AudioMixerGroup> outputMixerParents, AudioPlayback excludePlayback = null, AudioPlaybackSettings.FadeSettings fadeOut = default)
		{
			// Collect the groups once for all players.
			AudioMixerGroup[] groups = AudioPlayerUtils.GetMixerGroupsWithChildren(outputMixerParents).ToArray();
			if (groups.Length == 0)
				return;

			// Iterate backwards by index - event handlers may enable / disable players, modifying the list.
			for (int i = s_ActivePlayers.Count - 1; i >= 0; i--) {
				if (i >= s_ActivePlayers.Count)
					continue;

				s_ActivePlayers[i].StopAllWithOutputMixerGroupsImpl(groups, excludePlayback, fadeOut);
			}
		}

		protected virtual void StopAllWithOutputMixerGroupsImpl(AudioMixerGroup[] outputMixersWithChildren, AudioPlayback excludePlayback = null, AudioPlaybackSettings.FadeSettings fadeOut = default)
		{
			for (int i = m_ActivePlaybacks.Count - 1; i >= 0; i--) {
				// Event handlers may have stopped other playbacks, shrinking the list.
				if (i >= m_ActivePlaybacks.Count)
					continue;

				var playback = m_ActivePlaybacks[i];
				if (excludePlayback != playback && AudioPlayerUtils.IsRoutedToAnyGroup(playback.OutputMixer, outputMixersWithChildren)) {
					StopInterruptedPlayback(playback, fadeOut);
				}
			}
		}

		/// <summary>
		/// Count the other sounds coming from the same conductor asset.
		/// Those already fading out to stop or not sounding yet (see <see cref="AudioPlayback.IsWaitingToPlay"/>) are not counted.
		/// </summary>
		/// <param name="playback">Excluded from the count.</param>
		/// <param name="scope">Count on all active players or only on the playback's player.</param>
		public static int CountOtherInstances(AudioPlayback playback, AudioPlayerScope scope)
		{
			if (scope == AudioPlayerScope.PerPlayerObject)
				return playback.Player.CountOtherInstancesImpl(playback);

			int count = 0;
			foreach (AudioPlayer player in s_ActivePlayers) {
				count += player.CountOtherInstancesImpl(playback);
			}

			return count;
		}

		private int CountOtherInstancesImpl(AudioPlayback playback)
		{
			int count = 0;

			foreach (AudioPlayback other in m_ActivePlaybacks) {
				if (other == playback || !other.IsPlaying || other.IsStopping || other.IsWaitingToPlay)
					continue;

				if (other.IsFromConductorAsset(playback.ConductorAsset)) {
					count++;
				}
			}

			return count;
		}

		/// <summary>
		/// Does the playback have any of the given tags. Missing (null) tags are ignored.
		/// </summary>
		protected static bool HasAnyTag(AudioPlayback playback, AudioTag[] tags)
		{
			// No LINQ to avoid garbage.
			foreach (var tag in playback.Tags) {
				if (tag != null && Array.IndexOf(tags, tag) != -1)
					return true;
			}

			return false;
		}

		/// <summary>
		/// Fades out or instantly releases the playback, raising <see cref="PlaybackStopped"/> if not already raised.
		/// </summary>
		internal void StopInterruptedPlayback(AudioPlayback playback, AudioPlaybackSettings.FadeSettings fadeOut)
		{
			if (fadeOut.IsUsed) {
				// Handles the fade, event and release. Does nothing if already fading out.
				Stop(playback, fadeOut);
				return;
			}

			// If it was already fading out, PlaybackStopped was raised when the fade started.
			if (playback.StopFadeCoroutine == null) {
				// Before actually releasing the playback, so it can be used by the event.
				PlaybackStopped?.Invoke(playback);
			}

			ReleaseAudioPlayback(playback);
		}

		internal static void RaisePlaybackLimitMuteChanged(AudioPlayback playback)
		{
			if (playback.IsMutedByLimit) {
				PlaybackMutedByLimit?.Invoke(playback);
			} else {
				PlaybackUnmutedByLimit?.Invoke(playback);
			}
		}

		#endregion

		/// <summary>
		/// Plays an asset (selecting a conductor by its conditions) or a standalone conductor with the given settings.
		/// </summary>
		private IEnumerator StartConductorsPlayback(AudioPlaybackSettings settings, ConductorEntry[] conductors, UnityEngine.Object conductorAsset, AudioPlayback playback)
		{
			playback.IsUsingConductors = true;
			playback.ConductorAsset = conductorAsset;
			playback.AudioSource.outputAudioMixerGroup = settings.GetEffectiveOutputMixer();
			playback.AudioSource.loop = settings.Repeat.IsLoop;
			playback.Repeat = settings.Repeat;
			playback.Tags = settings.Tags;
			playback.LimitGroup = settings.LimitGroup;
			playback.Priority = settings.Priority;

			playback.Template = settings.Template;
			ApplyTemplate(playback, settings.Template);	// Skips copy if template is the same as last time.
			playback.AudioSource.priority = settings.GetAudioSourcePriority();	// Always overrides the template.

			if (settings.Interrupter != null) {
				settings.Interrupter.Interrupt(playback);
			}

			// After the interrupter, as it may have freed a slot or set a limit.
			if (!AudioLimiter.TryEnter(playback)) {
				playback.WasCancelled = true;
				FinishConductorPlayback(playback);
				yield break;
			}

			if (settings.Delay > 0f) {
				yield return WaitUnpausedDelay(settings.Delay);
			}

			// Before the conductor plays, so the sound starts silent. Only once, not on every loop.
			playback.StartFadeIn(settings.FadeIn);

			AudioSource source = playback.AudioSource;

			bool customLoop;
			do {
				customLoop = false;

				var conductorEntry = conductors.FirstOrDefault(entry => entry.Conditions == null || entry.Conditions.All(c => c?.IsAllowed(ConductorsConditionContext, playback) ?? true));
				var conductor = conductorEntry.Conductor;
				if (conductor != null) {

					// If conductor has custom logic other than just playing a looped sound,
					// we implement the loop. Normal sounds should still loop via the source itself,
					// which should drop any playback gaps between loops.
					if (settings.Repeat.IsRepeating && !(conductor is Playback.PlayAudioConductor)) {
						customLoop = true;
						source.loop = false;
					}

					ApplyFilters(playback, conductorEntry.Filters);

					playback.Conductor = conductor;
					yield return conductor.Play(playback);
					playback.Conductor = null;

				} else {

					if (settings.Repeat.IsRepeating) {
						// If no match, keep looping untill we get a match according to the loop pattern.
						yield return null;
						customLoop = true;
						continue;
					} else {
						playback.WasCancelled = true;
						break;
					}
				}

				if (customLoop) {
					do {
						yield return null;
					} while (this && (source.isPlaying || IsPaused));

					if (this == null)
						yield break;
				}

				if (settings.Repeat.IsInterval) {
					float waitTime = settings.Repeat.RollInterval();
					float passedTime = 0.0f;

					while (passedTime <= waitTime && settings.Repeat.IsRepeating) {
						yield return null;

						if (this == null)
							yield break;

						if (!IsPaused && !source.isPlaying) {
							passedTime += Time.unscaledDeltaTime;
						}
					}
				}

			} while (settings.Repeat.IsInterval || customLoop);

			FinishConductorPlayback(playback);
		}

		private IEnumerator WaitUnpausedDelay(float delay)
		{
			float waitTime = 0f;
			while (waitTime < delay) {
				yield return null;

				if (!IsPaused) {
					waitTime += Time.unscaledDeltaTime;
				}
			}
		}

		private void FinishConductorPlayback(AudioPlayback playback)
		{
			// Signal that conductor finished playing (which doesn't mean the audio finished).
			playback.HasConductorFinished = true;
			if (!playback.IsPlaying) {
				ReleaseAudioPlayback(playback);
			}
		}

		private void StartResourcePlayback(AudioResource resource, float delay, AudioPlayback playback)
		{
			playback.IsUsingConductors = false;
			playback.AudioSource.outputAudioMixerGroup = m_OutputMixer ? m_OutputMixer : (m_Template ? m_Template.outputAudioMixerGroup : null);
			playback.AudioSource.loop = m_Repeat.IsLoop;
			playback.Repeat = m_Repeat;
			playback.Tags = Array.Empty<AudioTag>();

			playback.Template = m_Template;
			ApplyTemplate(playback, playback.Template); // Skips copy if template is the same as last time.
			ApplyFilters(playback, null);	// Source may have the filters of the last conductor.

			playback.AudioSource.resource = resource;

			if (delay <= 0f) {
				playback.AudioSource.Play();
			} else {
				playback.AudioSource.PlayDelayed(delay);
			}

			playback.HasConductorFinished = true; // No conductor for normal audio resource.
		}

		/// <summary>
		/// Called every frame while the player is disabled, but still playing.
		/// </summary>
		internal void UpdateFromGlobalPool()
		{
			if (this == null) {
				// Unity doesn't call OnDestroy() if the object was never active.
				ReleaseAllPlaybacks();
			} else {
				Update();
			}

			if (m_ActivePlaybacks.Count == 0 && m_IsUpdatedByGlobalPool) {
				StopUpdateByGlobalPool();
				s_ActivePlayers.Remove(this);
			}
		}

		private void StartUpdateByGlobalPool()
		{
			if (m_IsUpdatedByGlobalPool)
				return;

			m_IsUpdatedByGlobalPool = true;
			AudioSourcesGlobalPool.Instance.UpdatePlayer(this);

			// Not in the list if the sound was started while disabled.
			if (!s_ActivePlayers.Contains(this)) {
				s_ActivePlayers.Add(this);
			}
		}

		private void StopUpdateByGlobalPool()
		{
			if (!m_IsUpdatedByGlobalPool)
				return;

			m_IsUpdatedByGlobalPool = false;
			AudioSourcesGlobalPool.Instance?.ForgetPlayer(this);	// Pool is gone if quitting.
		}

		protected virtual void Update()
		{
			if (IsPaused)
				return;

			for (int i = 0; i < m_ActivePlaybacks.Count; i++) {
				AudioPlayback playback = m_ActivePlaybacks[i];

				// Will be handled by the coroutine itself.
				if (playback.StopFadeCoroutine != null)
					continue;

				if (!playback.IsPlaying) {
					// Will remove state from list.
					ReleaseAudioPlayback(playback);
					--i;
					continue;
				}

				// Global pool sources are not children of this object, so we need to update their position manually.
				if (playback.SourcesPoolMode == AudioSourcesPoolMode.GlobalPool) {
					playback.AudioSource.transform.position = transform.position;
				}

				bool isLoopWithIntervalMode = !playback.IsUsingConductors && playback.Repeat.IsInterval;
				if (isLoopWithIntervalMode) {

					if (playback.AudioSource.isPlaying != playback.LastIsPlayingForLoopWithInterval) {
						if (!playback.AudioSource.isPlaying) {
							playback.NextPlayTime = Time.unscaledTime + playback.Repeat.RollInterval();
						}
						playback.LastIsPlayingForLoopWithInterval = playback.AudioSource.isPlaying;
					}

					if (!playback.AudioSource.isPlaying && Time.unscaledTime >= playback.NextPlayTime) {
						playback.AudioSource.Play();
					}
				}
			}
		}

		private AudioPlayback AcquireAudioPlayback()
		{
			AudioPlayback playback;

			if (m_AudioSourcesPool.Count > 0 && m_SourcesPoolMode != AudioSourcesPoolMode.GlobalPool) {
				var source = m_AudioSourcesPool.Dequeue();
				source.playOnAwake = false;
				source.resource = null;
				source.outputAudioMixerGroup = null;
				source.loop = false;
				source.mute = m_Mute;
				// Details will be set by the user template.

#if UNITY_EDITOR || UNITY_PS4 || UNITY_PS5
				if (GamepadOutputIndex >= 0) {
					source.PlayOnGamepad(GamepadOutputIndex);
				} else {
					source.DisableGamepadOutput();
				}
#endif

				playback = new AudioPlayback(this, source, m_SourcesPoolMode, Time.unscaledTime);
				playback.Volume = m_Volume;
				m_ActivePlaybacks.Add(playback);

				return playback;
			}

			switch (m_SourcesPoolMode) {
				case AudioSourcesPoolMode.PlayerObjectPool:
					playback = new AudioPlayback(this, gameObject.AddComponent<AudioSource>(), m_SourcesPoolMode, Time.unscaledTime);
					break;

				case AudioSourcesPoolMode.PlayerChildPool:
					var childContainer = transform.Find(ChildPoolContainerName);
					if (childContainer == null) {
						childContainer = new GameObject(ChildPoolContainerName).transform;
						childContainer.SetParent(transform, worldPositionStays: false);
					}

					playback = new AudioPlayback(this, childContainer.gameObject.AddComponent<AudioSource>(), m_SourcesPoolMode, Time.unscaledTime);
					break;

				case AudioSourcesPoolMode.GlobalPool:
					// Editor is quitting, pool is gone.
					if (AudioSourcesGlobalPool.Instance == null)
						return null;

					playback = new AudioPlayback(this, AudioSourcesGlobalPool.Instance.AcquireAudioSource(), m_SourcesPoolMode, Time.unscaledTime);
					playback.AudioSource.transform.position = transform.position;   // Global pool sources are not children of this object, so we need to set their position manually.

					// Coroutines will run on the remote AudioSource, so they don't stop when the player gets disabled.
					if (CanPlayWhenDisabled) {
						playback.CoroutineRunner = playback.AudioSource.GetComponent<AudioPlayback.GlobalAudioCoroutinesRunner>() ??
						                           playback.AudioSource.gameObject.AddComponent<AudioPlayback.GlobalAudioCoroutinesRunner>();
					}
					break;

				default: throw new NotSupportedException("Unsupported location type " + m_SourcesPoolMode);
			}

			playback.AudioSource.playOnAwake = false;
			playback.Volume = m_Volume;
			playback.AudioSource.mute = m_Mute;

#if UNITY_EDITOR || UNITY_PS4 || UNITY_PS5
			if (GamepadOutputIndex >= 0) {
				playback.AudioSource.PlayOnGamepad(GamepadOutputIndex);
			} else {
				playback.AudioSource.DisableGamepadOutput();
			}
#endif

			m_ActivePlaybacks.Add(playback);

			if (!IsEnabledInHierarchy) {
				StartUpdateByGlobalPool();
			}

			return playback;
		}

		private void ReleaseAudioPlayback(AudioPlayback playback, bool stopSource = true)
		{
			if (playback.AudioSource == null) {
				m_ActivePlaybacks.Remove(playback);
				AudioLimiter.Leave(playback);
				return;
			}

			if (stopSource) {
				playback.AudioSource.Stop();
			}

			playback.StopConductorCoroutine();
			playback.StopPauseFadeCoroutine();
			playback.StopStopFadeCoroutine();
			playback.StopFadeInCoroutine();
			playback.StopLimitFadeCoroutine();

			switch (playback.SourcesPoolMode) {
				case AudioSourcesPoolMode.PlayerObjectPool:
				case AudioSourcesPoolMode.PlayerChildPool:
					m_AudioSourcesPool.Enqueue(playback.AudioSource);
					break;
				case AudioSourcesPoolMode.GlobalPool:
					AudioSourcesGlobalPool.Instance?.ReleaseAudioSource(playback.AudioSource);
					break;
			}

			m_ActivePlaybacks.Remove(playback);

			// Prevent users from using this playback.
			playback.Player = null;
			playback.AudioSource = null;

			AudioLimiter.Leave(playback);
		}

		/// <summary>
		/// Should template cache be used?
		/// If you plan to change audio source settings while it is playing, clear this flag,
		/// so you get a fresh template copy every time.
		/// </summary>
		[NonSerialized]
		public bool UseTemplateCache = true;

		/// <summary>
		/// Remove the used template from the cache for this playback.
		/// Call this when you change the audio source details after template was applied.
		/// </summary>
		public void ForgetUsedTemplate(AudioPlayback playback)
		{
			if (playback.SourcesPoolMode == AudioSourcesPoolMode.GlobalPool) {
				var lastTemplateComponent = playback.AudioSource.GetComponent<LastTemplateUsed>();
				if (lastTemplateComponent) {
					lastTemplateComponent.RemoveFilters();
					GameObject.DestroyImmediate(lastTemplateComponent);
				}

			} else {
				m_LastTemplatesUsed.Remove(playback.AudioSource);
			}
		}

		// Applies template if not already applied (cached).
		// Properties other than pitch, priority and volume won't be set if same template was applied, so don't change them or they will leak.
		private void ApplyTemplate(AudioPlayback playback, AudioSource template)
		{
			var destination = playback.AudioSource;
			bool doCopy = false;
			LastTemplateUsed lastTemplateComponent = null;

			if (playback.SourcesPoolMode == AudioSourcesPoolMode.GlobalPool) {

				if (playback.AudioSource.TryGetComponent(out lastTemplateComponent)) {
					// Not cached means the last user may have modified the source - copy again.
					if (lastTemplateComponent.TemplateUsed != template || !lastTemplateComponent.IsCached) {
						lastTemplateComponent.TemplateUsed = template;
						doCopy = true;
					}

				} else {
					lastTemplateComponent = playback.AudioSource.gameObject.AddComponent<LastTemplateUsed>();
					lastTemplateComponent.TemplateUsed = template;
					doCopy = true;
				}

				// Pooled sources are shared between players - mark it so the next user re-copies the template.
				lastTemplateComponent.IsCached = UseTemplateCache;


			} else {

				if (!UseTemplateCache) {
					// Don't keep stale entries, in case the flag gets set later.
					m_LastTemplatesUsed.Remove(playback.AudioSource);

				} else if (!m_LastTemplatesUsed.TryGetValue(playback.AudioSource, out AudioSource lastTemplate) || lastTemplate != template) {
					m_LastTemplatesUsed[playback.AudioSource] = template;

					doCopy = true;
				}
			}

			bool isSelectedInEditor = false;
#if UNITY_EDITOR
			isSelectedInEditor = template && (UnityEditor.Selection.activeGameObject == template.gameObject || UnityEditor.Selection.activeObject is AudioPlayerAsset selectedAsset && selectedAsset.Settings.Template == template);
#endif

			if (doCopy || isSelectedInEditor || !UseTemplateCache) {

				if (template) {
					AudioCopyUtils.CopyAudioSourceDetails(destination, template);

					// Can't have filters on object with multiple audio sources, so only global pool is supporting them, as it uses one-object-per-source.
					if (playback.SourcesPoolMode == AudioSourcesPoolMode.GlobalPool) {

						lastTemplateComponent.RemoveFilters();

						foreach (var component in template.GetComponents<Behaviour>()) {

							if (component is AudioSource)
								continue;

							if (!IsAudioFilter(component.GetType()))
								continue;

							var filterComponent = (Behaviour) destination.GetComponent(component.GetType());
							if (filterComponent == null) {
								filterComponent = (Behaviour) destination.gameObject.AddComponent(component.GetType());
							}

							AudioCopyUtils.CopyAudioFilter(filterComponent, component);
							lastTemplateComponent.TemplateFilters.Add(filterComponent);
						}
					}

				} else {
					// No Template

					AudioCopyUtils.ResetAudioSourceDetails(destination);

					// Can't have filters on object with multiple audio sources, so only global pool is supporting them, as it uses one-object-per-source.
					if (playback.SourcesPoolMode == AudioSourcesPoolMode.GlobalPool) {

						lastTemplateComponent.RemoveFilters();
					}
				}
			}

			playback.AudioSource.pitch = template ? template.pitch : 1f;
			playback.AudioSource.priority = template ? template.priority : 128;
		}

		// Sets up the filters of the conductor, after the template's own. Call it every time a conductor starts, as the values may be random.
		// The components are left on the source, so the next sound with the same filters can reuse them.
		private void ApplyFilters(AudioPlayback playback, AudioFilterSettings[] filters)
		{
			bool hasFilters = filters != null && filters.Length > 0;

			if (playback.SourcesPoolMode != AudioSourcesPoolMode.GlobalPool) {
				if (hasFilters) {
					Debug.LogWarning($"Filters of \"{playback.DebugContext}\" are skipped, because player \"{name}\" doesn't use {nameof(AudioSourcesPoolMode.GlobalPool)}.", this);
				}
				return;
			}

			// May be missing if the template was forgotten.
			if (!playback.AudioSource.TryGetComponent(out LastTemplateUsed lastTemplate)) {
				if (!hasFilters)
					return;

				lastTemplate = playback.AudioSource.gameObject.AddComponent<LastTemplateUsed>();
				lastTemplate.IsCached = false;
			}

			lastTemplate.RestoreTemplateFilters();

			if (!hasFilters) {
				foreach (Behaviour component in lastTemplate.ConductorFilters) {
					component.enabled = false;
				}
				return;
			}

			if (!lastTemplate.CanReuseConductorFilters(filters)) {
				lastTemplate.RemoveConductorFilters();
			}

			for (int i = 0; i < filters.Length; i++) {
				AudioFilterSettings filter = filters[i];
				if (filter == null || IsDuplicateFilter(filters, i))
					continue;

				// Unity allows only one filter of a type per object, so use the template's one if there is such.
				Behaviour component = lastTemplate.FindTemplateFilter(filter.ComponentType);
				if (component) {
					lastTemplate.ChangedTemplateFilters.Add(component);
				} else {
					component = lastTemplate.ConductorFilters.Find(c => c.GetType() == filter.ComponentType);
					if (component == null) {
						component = (Behaviour) playback.AudioSource.gameObject.AddComponent(filter.ComponentType);
						lastTemplate.ConductorFilters.Add(component);
					}
				}

				component.enabled = true;
				filter.Apply(component);
			}
		}

		private static bool IsDuplicateFilter(AudioFilterSettings[] filters, int index)
		{
			for (int i = 0; i < index; i++) {
				if (filters[i] != null && filters[i].ComponentType == filters[index].ComponentType)
					return true;
			}

			return false;
		}

		// Unity filter or a custom component with OnAudioFilterRead().
		private static bool IsAudioFilter(Type type)
		{
			if (!s_IsFilterType.TryGetValue(type, out bool isFilter)) {
				var flags = System.Reflection.BindingFlags.Instance |
				            System.Reflection.BindingFlags.Public |
				            System.Reflection.BindingFlags.NonPublic |
				            System.Reflection.BindingFlags.DeclaredOnly
				            ;

				// Traverse the parents as we use DeclaredOnly because private methods won't be found if declared in the base class.
				for (var t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType) {
					if (t.GetMethod("OnAudioFilterRead", flags) != null) {
						isFilter = true;
						break;
					}
				}
				s_IsFilterType[type] = isFilter;
			}
			return isFilter;
		}

		internal class LastTemplateUsed : MonoBehaviour
		{
			public AudioSource TemplateUsed;
			public bool IsCached = true;	// False if the template was applied without caching - source may have been modified.

			public List<Behaviour> TemplateFilters = new List<Behaviour>();			// Copied from the template.
			public List<Behaviour> ChangedTemplateFilters = new List<Behaviour>();	// Template filters with values set by the conductor's filters.
			public List<Behaviour> ConductorFilters = new List<Behaviour>();		// Added by the conductor's filters.

			public Behaviour FindTemplateFilter(Type type)
			{
				foreach (Behaviour component in TemplateFilters) {
					if (component && component.GetType() == type)
						return component;
				}

				return null;
			}

			public void RestoreTemplateFilters()
			{
				foreach (Behaviour component in ChangedTemplateFilters) {
					if (component && TemplateUsed && TemplateUsed.TryGetComponent(component.GetType(), out Component original)) {
						AudioCopyUtils.CopyAudioFilter(component, (Behaviour) original);
					}
				}
				ChangedTemplateFilters.Clear();
			}

			/// <summary>
			/// Are the components the same and in the same order? The order matters for how it sounds.
			/// </summary>
			public bool CanReuseConductorFilters(AudioFilterSettings[] filters)
			{
				int count = 0;
				for (int i = 0; i < filters.Length; i++) {
					AudioFilterSettings filter = filters[i];
					if (filter == null || IsDuplicateFilter(filters, i) || FindTemplateFilter(filter.ComponentType))
						continue;

					if (count >= ConductorFilters.Count || !ConductorFilters[count] || ConductorFilters[count].GetType() != filter.ComponentType)
						return false;

					count++;
				}

				return count == ConductorFilters.Count;
			}

			public void RemoveConductorFilters()
			{
				foreach (Behaviour component in ConductorFilters) {
					DestroyImmediate(component);
				}
				ConductorFilters.Clear();
			}

			public void RemoveFilters()
			{
				RemoveConductorFilters();

				foreach (Behaviour component in TemplateFilters) {
					DestroyImmediate(component);
				}
				TemplateFilters.Clear();
				ChangedTemplateFilters.Clear();
			}
		}
	}
}
