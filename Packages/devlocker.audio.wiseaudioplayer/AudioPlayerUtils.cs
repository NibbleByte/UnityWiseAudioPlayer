using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace DevLocker.Audio.Utils
{
	/// <summary>
	/// Shared constants and helpers used by the audio data helper structs below
	/// (<see cref="ResourceWithVolume"/>, <see cref="ClipWithVolume"/>, <see cref="ClipWithVolumePitch"/>, <see cref="ClipWithVolumePitchWeight"/>).
	/// </summary>
	public static class AudioPlayerUtils
	{
		// To comply with music theory, the size of pitch difference should use semitones or cents.
		// One octave corresponding to a doubling of frequency. For example, the frequency one octave above 40 Hz is 80 Hz. In other words - power of two.
		// Semitone is the smallest musical step (white-to-black keys on piano distance).
		// Each octave is 12 semitones. To move a frequency up one octave you multiply by 2. So to move a frequency up one semitone you multiply by 2^(1/12)= 1.059463
		// Each semitone has 100 cent units. So to move a frequency up one cent you multiply by 2^(1/1200)= 1.0005777895065548592967925757932
		// Read more here: https://www.reddit.com/r/Unity3D/comments/18ycc02/sharing_a_really_basic_but_useful_tip_if_theres_a/
		// We use cents, because Unity uses cents in their AudioRandomContainer.
		public const float CentPitchSize = 1.0005777895065548592967925757932f;
		public const string CentPitchHint = "Pitch sequence in cents. One semitone has 100 cents. One octave has 12 semitones.\nPrefer using semitone pitches, e.g. 100, 200, 400, etc.\n0 means no pitch change.";
		
		/// <summary>
		/// Name of the root group of every audio mixer. Unity doesn't allow renaming it.
		/// </summary>
		public const string MasterMixerGroupName = "Master";

		public const float MinVolumeDB = -80f;
		public const float MaxVolumeDB = 0f;

		/// <summary>
		/// Limits used by the editor slider when drawing the volume randomization range. Values can still be typed in manually.
		/// </summary>
		public const int MinVolumeRangeDB = -20;
		public const int MaxVolumeRangeDB = 20;

		/// <summary>
		/// Limits used by the editor slider when drawing the pitch randomization range. Values can still be typed in manually.
		/// </summary>
		public const int MinPitchRangeCents = -1200;
		public const int MaxPitchRangeCents = 1200;

		public const string VolumeDBHint = "Decibels in range [-80, 0]";
		public const string VolumeRangeHint = "Random volume offset in whole decibels, rolled on every play and added on top of the clip volume.\nThe final volume is clamped to [-80, 0] dB.";
		public const string PitchRangeHint = "Random pitch offset in cents, rolled on every play and added on top of the clip pitch.\n\n" + CentPitchHint;
		public const string UsePitchRangeHint = "A pitch will randomly be selected from this range.\nHas priority over the pitches list - if used, the list is ignored.\n\n" + CentPitchHint;
		public const int MinWeight = 0;
		public const int MaxWeight = 100;
		public const int DefaultWeight = 50;
		public const string WeightHint = "Random pick weight [0, 100]. The chance of a clip is its weight divided by the sum of all weights.\nUsed only in Random mode. 0 means the clip is never picked (if all weights are 0, every clip has an equal chance).";
		public const string RangeStepHint ="Roll only values divisible by this step (positive or negative), so the randomization is noticeable enough.\nExample: range [-200, 200] with step 100 rolls -200, -100, 0, 100 or 200.\n\n0 means no step - any value in the range.";

		/// <summary>
		/// Returns the given mixer group and all of its child groups in the same mixer.
		/// </summary>
		public static IEnumerable<AudioMixerGroup> GetMixerGroupWithChildren(AudioMixerGroup group)
		{
			// Unity doesn't expose the groups hierarchy at runtime, the only API is FindMatchingGroups(), sad.
			AudioMixer mixer = group.audioMixer;

			// Group paths look like "Master/Music/Ambient". The root group is always called "Master" (can't be renamed),
			// and all paths start with it.
			if (group.name == MasterMixerGroupName) {
				foreach (AudioMixerGroup child in mixer.FindMatchingGroups(MasterMixerGroupName)) {
					yield return child;
				}
				yield break;
			}

			yield return group;

			foreach (AudioMixerGroup child in mixer.FindMatchingGroups("/" + group.name + "/")) {
				yield return child;
			}
		}

		/// <summary>
		/// Returns the given mixer groups and all of their child groups.
		/// </summary>
		public static IEnumerable<AudioMixerGroup> GetMixerGroupsWithChildren(IEnumerable<AudioMixerGroup> groups)
		{
			foreach (AudioMixerGroup group in groups) {
				if (group == null)
					continue;

				foreach (AudioMixerGroup child in GetMixerGroupWithChildren(group)) {
					yield return child;
				}
			}
		}

		/// <summary>
		/// Is the given mixer group one of the provided groups, or is its mixer routed (nested) into one of them.
		/// </summary>
		public static bool IsRoutedToAnyGroup(AudioMixerGroup group, AudioMixerGroup[] groups)
		{
			// Walk up through nested mixers - a mixer can output into a group of another mixer.
			// Depth limit protects against routing loops.
			for (int depth = 0; group != null && depth < 16; depth++) {
				if (Array.IndexOf(groups, group) != -1)
					return true;

				group = group.audioMixer.outputAudioMixerGroup;
			}

			return false;
		}

		/// <summary>
		/// Roll the volume randomization range (if used) on top of the constant volume, plus any additional offset
		/// (for example rolled by the conductor itself). Result is in decibels.
		/// </summary>
		public static float RollVolumeDB(float volumeDB, bool useVolumeRange, VolumeRange volumeRange, int extraOffsetDB = 0)
		{
			int offsetDB = extraOffsetDB + (useVolumeRange ? volumeRange.Roll() : 0);

			return Mathf.Clamp(volumeDB + offsetDB, MinVolumeDB, MaxVolumeDB);
		}

		/// <summary>
		/// Random value in the [min, max] range, divisible by the step (positive or negative).
		/// Step of 0 means no step - any value in the range.
		/// If no multiple of the step fits in the range, the step is ignored.
		/// </summary>
		public static int RollRange(int min, int max, int step)
		{
			if (min > max) {
				int swap = min;
				min = max;
				max = swap;
			}

			step = Mathf.Abs(step);

			if (step > 0) {
				int firstStep = Mathf.CeilToInt((float) min / step);
				int lastStep = Mathf.FloorToInt((float) max / step);

				if (firstStep <= lastStep)
					return UnityEngine.Random.Range(firstStep, lastStep + 1) * step;
			}

			return UnityEngine.Random.Range(min, max + 1);
		}
	}

	/// <summary>
	/// Random volume offset in whole decibels. Roll it once per play.
	/// </summary>
	[Serializable]
	public struct VolumeRange
	{
		[FieldUnitDecorator("dB", AudioPlayerUtils.VolumeRangeHint)]
		public int MinDB;

		[FieldUnitDecorator("dB", AudioPlayerUtils.VolumeRangeHint)]
		public int MaxDB;

		[FieldUnitDecorator("dB", AudioPlayerUtils.RangeStepHint, MinValue = 0f)]
		public int StepDB;

		public bool IsUsed => MinDB != 0 || MaxDB != 0;

		/// <summary>
		/// Random volume offset in decibels - rolls a new value on every call.
		/// </summary>
		public int Roll() => AudioPlayerUtils.RollRange(MinDB, MaxDB, StepDB);
	}

	/// <summary>
	/// Random pitch offset in cents. Roll it once per play.
	/// </summary>
	[Serializable]
	public struct PitchRange
	{
		[FieldUnitDecorator("ct", AudioPlayerUtils.PitchRangeHint)]
		public int Min;

		[FieldUnitDecorator("ct", AudioPlayerUtils.PitchRangeHint)]
		public int Max;

		[FieldUnitDecorator("ct", AudioPlayerUtils.RangeStepHint, MinValue = 0f)]
		public int Step;

		public bool IsUsed => Min != 0 || Max != 0;

		/// <summary>
		/// Random pitch offset in cents - rolls a new value on every call.
		/// </summary>
		public int Roll() => AudioPlayerUtils.RollRange(Min, Max, Step);
	}

	/// <summary>
	/// Random value between min and max. Same min and max means a fixed value.
	/// Add <see cref="FloatRangeAttribute"/> to the field to draw it with a slider.
	/// </summary>
	[Serializable]
	public struct FloatRange
	{
		public float Min;
		public float Max;

		public FloatRange(float value) : this(value, value) { }

		public FloatRange(float min, float max)
		{
			Min = min;
			Max = max;
		}

		// Random.Range() may be slightly off for the same min and max, so keep fixed values exact.
		public float Roll() => Min == Max ? Min : UnityEngine.Random.Range(Min, Max);

		/// <summary>
		/// Use for frequencies and other values where the ratio is what you hear: 100 to 200 is as likely as 1000 to 2000.
		/// Values must be positive.
		/// </summary>
		public float RollLogarithmic()
		{
			if (Min <= 0f || Max <= 0f || Min == Max)
				return Roll();

			return Min * Mathf.Pow(Max / Min, UnityEngine.Random.value);
		}
	}

	/// <summary>
	/// Limits and unit of a <see cref="FloatRange"/> field.
	/// </summary>
	public class FloatRangeAttribute : PropertyAttribute
	{
		public readonly float Min;
		public readonly float Max;
		public readonly string Unit;

		/// <summary>
		/// Should the slider be logarithmic? Useful for frequencies. Limits must be positive.
		/// </summary>
		public bool Logarithmic;

		public FloatRangeAttribute(float min, float max, string unit = "")
		{
			Min = min;
			Max = max;
			Unit = unit;
		}
	}

	/// <summary>
	/// Use in conductors to show audio with volume.
	/// </summary>
	[Serializable]
	public struct ResourceWithVolume
	{
		public AudioResource Resource;

		/// <summary>
		/// Constant volume, without the randomization range. Check <see cref="GetPlayVolume"/>.
		/// </summary>
		public float Volume => AudioVolumeUtils.DecibelToFloat(VolumeDB);

		[FieldUnitDecorator("dB", AudioPlayerUtils.VolumeDBHint, MinValue = AudioPlayerUtils.MinVolumeDB, MaxValue = AudioPlayerUtils.MaxVolumeDB)]
		public float VolumeDB;

		[Tooltip(AudioPlayerUtils.VolumeRangeHint)]
		public bool UseVolumeRange;

		[Tooltip(AudioPlayerUtils.VolumeRangeHint)]
		public VolumeRange VolumeRange;

		/// <summary>
		/// Volume to be used for a single playback - rolls the randomization range if used, so call it only once per play.
		/// Pass any additional offset in decibels (for example rolled by the conductor itself).
		/// </summary>
		public float GetPlayVolume(int extraOffsetDB = 0) => AudioVolumeUtils.DecibelToFloat(GetPlayVolumeDB(extraOffsetDB));

		/// <inheritdoc cref="GetPlayVolume"/>
		public float GetPlayVolumeDB(int extraOffsetDB = 0) => AudioPlayerUtils.RollVolumeDB(VolumeDB, UseVolumeRange, VolumeRange, extraOffsetDB);
	}

	/// <summary>
	/// Use in conductors to show audio with volume.
	/// HINT: also check <see cref="ClipWithVolumePitch"/>
	/// </summary>
	[Serializable]
	public struct ClipWithVolume
	{
		public AudioClip Clip;

		/// <summary>
		/// Constant volume, without the randomization range. Check <see cref="GetPlayVolume"/>.
		/// </summary>
		public float Volume => AudioVolumeUtils.DecibelToFloat(VolumeDB);

		[FieldUnitDecorator("dB", AudioPlayerUtils.VolumeDBHint, MinValue = AudioPlayerUtils.MinVolumeDB, MaxValue = AudioPlayerUtils.MaxVolumeDB)]
		public float VolumeDB;

		[Tooltip(AudioPlayerUtils.VolumeRangeHint)]
		public bool UseVolumeRange;

		[Tooltip(AudioPlayerUtils.VolumeRangeHint)]
		public VolumeRange VolumeRange;

		/// <summary>
		/// Volume to be used for a single playback - rolls the randomization range if used, so call it only once per play.
		/// Pass any additional offset in decibels (for example rolled by the conductor itself).
		/// </summary>
		public float GetPlayVolume(int extraOffsetDB = 0) => AudioVolumeUtils.DecibelToFloat(GetPlayVolumeDB(extraOffsetDB));

		/// <inheritdoc cref="GetPlayVolume"/>
		public float GetPlayVolumeDB(int extraOffsetDB = 0) => AudioPlayerUtils.RollVolumeDB(VolumeDB, UseVolumeRange, VolumeRange, extraOffsetDB);
	}

	/// <summary>
	/// Use in conductors to show audio with volume.
	/// HINT: also check <see cref="ClipWithVolume"/>
	/// </summary>
	[Serializable]
	public struct ClipWithVolumePitch
	{
		public AudioClip Clip;

		/// <summary>
		/// Constant volume, without the randomization range. Check <see cref="GetPlayVolume"/>.
		/// </summary>
		public float Volume => AudioVolumeUtils.DecibelToFloat(VolumeDB);

		[FieldUnitDecorator("dB", AudioPlayerUtils.VolumeDBHint, MinValue = AudioPlayerUtils.MinVolumeDB, MaxValue = AudioPlayerUtils.MaxVolumeDB)]
		public float VolumeDB;

		[Tooltip(AudioPlayerUtils.VolumeRangeHint)]
		public bool UseVolumeRange;

		[Tooltip(AudioPlayerUtils.VolumeRangeHint)]
		public VolumeRange VolumeRange;

		[Tooltip(AudioPlayerUtils.UsePitchRangeHint)]
		public bool UsePitchRange;

		[Tooltip(AudioPlayerUtils.UsePitchRangeHint)]
		public PitchRange PitchRange;

		[Tooltip("A pitch will randomly be selected from this list.\nIgnored if the pitch range is used.\n\n" + AudioPlayerUtils.CentPitchHint)]
		[FieldUnitDecorator("ct", "Cents")]
		public int[] Pitches;

		/// <summary>
		/// Volume to be used for a single playback - rolls the randomization range if used, so call it only once per play.
		/// Pass any additional offset in decibels (for example rolled by the conductor itself).
		/// </summary>
		public float GetPlayVolume(int extraOffsetDB = 0) => AudioVolumeUtils.DecibelToFloat(GetPlayVolumeDB(extraOffsetDB));

		/// <inheritdoc cref="GetPlayVolume"/>
		public float GetPlayVolumeDB(int extraOffsetDB = 0) => AudioPlayerUtils.RollVolumeDB(VolumeDB, UseVolumeRange, VolumeRange, extraOffsetDB);

		public bool HasPitchesList => Pitches != null && Pitches.Length > 0;

		/// <summary>
		/// Does it have any pitch variation - either the range or the list.
		/// The range has priority over the list.
		/// </summary>
		public bool HasPitchVariation => UsePitchRange || HasPitchesList;

		/// <summary>
		/// Select a random pitch in cents. The pitch range has priority over the pitches list.
		/// Pass any additional offset in cents (for example rolled by the conductor itself).
		/// </summary>
		public int GetRandomPitch(int extraOffsetCents = 0)
		{
			if (UsePitchRange)
				return PitchRange.Roll() + extraOffsetCents;

			if (HasPitchesList)
				return Pitches[UnityEngine.Random.Range(0, Pitches.Length)] + extraOffsetCents;

			return extraOffsetCents;
		}
	}

	/// <summary>
	/// <see cref="ClipWithVolumePitch"/> plus a random pick weight. Use in collections played in random order.
	/// Converts implicitly to <see cref="ClipWithVolumePitch"/>, so it can be played the same way.
	/// NOTE: being a struct, new instances start with weight 0. Owners should replace all-zero weights with
	///		  <see cref="AudioPlayerUtils.DefaultWeight"/> in OnValidate (as PlayCollectionAudioConductor does).
	/// </summary>
	[Serializable]
	public struct ClipWithVolumePitchWeight
	{
		public AudioClip Clip;

		[Tooltip(AudioPlayerUtils.WeightHint)]
		public int Weight;

		/// <summary>
		/// Constant volume, without the randomization range. Check <see cref="GetPlayVolume"/>.
		/// </summary>
		public float Volume => AudioVolumeUtils.DecibelToFloat(VolumeDB);

		[FieldUnitDecorator("dB", AudioPlayerUtils.VolumeDBHint, MinValue = AudioPlayerUtils.MinVolumeDB, MaxValue = AudioPlayerUtils.MaxVolumeDB)]
		public float VolumeDB;

		[Tooltip(AudioPlayerUtils.VolumeRangeHint)]
		public bool UseVolumeRange;

		[Tooltip(AudioPlayerUtils.VolumeRangeHint)]
		public VolumeRange VolumeRange;

		[Tooltip(AudioPlayerUtils.UsePitchRangeHint)]
		public bool UsePitchRange;

		[Tooltip(AudioPlayerUtils.UsePitchRangeHint)]
		public PitchRange PitchRange;

		[Tooltip("A pitch will randomly be selected from this list.\nIgnored if the pitch range is used.\n\n" + AudioPlayerUtils.CentPitchHint)]
		[FieldUnitDecorator("ct", "Cents")]
		public int[] Pitches;

		public static implicit operator ClipWithVolumePitch(ClipWithVolumePitchWeight clip) => new ClipWithVolumePitch {
			Clip = clip.Clip,
			VolumeDB = clip.VolumeDB,
			UseVolumeRange = clip.UseVolumeRange,
			VolumeRange = clip.VolumeRange,
			UsePitchRange = clip.UsePitchRange,
			PitchRange = clip.PitchRange,
			Pitches = clip.Pitches,
		};

		/// <inheritdoc cref="ClipWithVolumePitch.GetPlayVolume"/>
		public float GetPlayVolume(int extraOffsetDB = 0) => ((ClipWithVolumePitch)this).GetPlayVolume(extraOffsetDB);

		/// <inheritdoc cref="ClipWithVolumePitch.GetPlayVolumeDB"/>
		public float GetPlayVolumeDB(int extraOffsetDB = 0) => ((ClipWithVolumePitch)this).GetPlayVolumeDB(extraOffsetDB);

		public bool HasPitchesList => Pitches != null && Pitches.Length > 0;

		/// <inheritdoc cref="ClipWithVolumePitch.HasPitchVariation"/>
		public bool HasPitchVariation => UsePitchRange || HasPitchesList;

		/// <inheritdoc cref="ClipWithVolumePitch.GetRandomPitch"/>
		public int GetRandomPitch(int extraOffsetCents = 0) => ((ClipWithVolumePitch)this).GetRandomPitch(extraOffsetCents);
	}
}
