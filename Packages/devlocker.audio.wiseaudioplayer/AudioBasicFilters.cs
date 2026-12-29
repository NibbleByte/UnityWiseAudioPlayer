using System;
using DevLocker.Audio.Utils;
using UnityEngine;

namespace DevLocker.Audio.Playback
{
	[Serializable]
	public class AudioLowPassFilterSettings : AudioFilterSettings<AudioLowPassFilter>
	{
		// Highest value of the cutoff curve (1.0) in Hz.
		private const float MaxCutoff = 22000f;

		[FloatRange(10f, MaxCutoff, "Hz", Logarithmic = true)]
		[Tooltip("Frequencies above this are removed, so the sound gets muffled. Lower is stronger, 22000 removes nothing.\n\n" +
			"If the template muffles the sound with distance (low-pass filter with a cutoff curve), the stronger of the two is used.\n\n" + RangeTooltip)]
		public FloatRange Cutoff = new FloatRange(5000f);

		[FloatRange(1f, 10f)]
		[Tooltip("Boosts the frequencies around the cutoff. 1 means no boost.\n\n" + RangeTooltip)]
		public FloatRange Resonance = new FloatRange(1f);

		protected override void Setup(AudioLowPassFilter filter)
		{
			float cutoff = Cutoff.RollLogarithmic();
			AnimationCurve distanceCurve = filter.customCutoffCurve;

			if (distanceCurve != null && distanceCurve.length > 1) {
				filter.customCutoffCurve = LimitCurve(distanceCurve, cutoff / MaxCutoff);
			} else {
				filter.cutoffFrequency = cutoff;
			}

			filter.lowpassResonanceQ = Resonance.Roll();
		}

		/// <summary>
		/// Same curve, but flat where it goes above the limit.
		/// </summary>
		private static AnimationCurve LimitCurve(AnimationCurve curve, float limit)
		{
			Keyframe[] keys = curve.keys;
			var limited = new AnimationCurve();

			for (int i = 0; i < keys.Length; i++) {
				Keyframe key = keys[i];
				bool isAbove = key.value > limit;

				if (i > 0 && isAbove != keys[i - 1].value > limit) {
					limited.AddKey(FindCrossing(curve, keys[i - 1].time, key.time, limit, fallsBelow: !isAbove));
				}

				limited.AddKey(isAbove ? new Keyframe(key.time, limit, 0f, 0f) : key);
			}

			return limited;
		}

		private static Keyframe FindCrossing(AnimationCurve curve, float startTime, float endTime, float limit, bool fallsBelow)
		{
			float length = endTime - startTime;

			for (int i = 0; i < 16; i++) {
				float middle = (startTime + endTime) * 0.5f;
				if (curve.Evaluate(middle) > limit == fallsBelow) {
					startTime = middle;
				} else {
					endTime = middle;
				}
			}

			// Flat on the side above the limit, the original slope on the other.
			float step = length * 0.001f;
			return fallsBelow
				? new Keyframe(endTime, limit, 0f, (curve.Evaluate(endTime + step) - curve.Evaluate(endTime)) / step)
				: new Keyframe(startTime, limit, (curve.Evaluate(startTime) - curve.Evaluate(startTime - step)) / step, 0f)
				;
		}
	}

	[Serializable]
	public class AudioHighPassFilterSettings : AudioFilterSettings<AudioHighPassFilter>
	{
		[FloatRange(10f, 22000f, "Hz", Logarithmic = true)]
		[Tooltip("Frequencies below this are removed, so the sound gets thinner. Higher is stronger, 10 removes nothing.\n\n" + RangeTooltip)]
		public FloatRange Cutoff = new FloatRange(500f);

		[FloatRange(1f, 10f)]
		[Tooltip("Boosts the frequencies around the cutoff. 1 means no boost.\n\n" + RangeTooltip)]
		public FloatRange Resonance = new FloatRange(1f);

		protected override void Setup(AudioHighPassFilter filter)
		{
			filter.cutoffFrequency = Cutoff.RollLogarithmic();
			filter.highpassResonanceQ = Resonance.Roll();
		}
	}

	[Serializable]
	public class AudioDistortionFilterSettings : AudioFilterSettings<AudioDistortionFilter>
	{
		[FloatRange(0f, 1f)]
		[Tooltip("How much to distort the sound.\n\n" + RangeTooltip)]
		public FloatRange Level = new FloatRange(0.5f);

		protected override void Setup(AudioDistortionFilter filter)
		{
			filter.distortionLevel = Level.Roll();
		}
	}

	[Serializable]
	public class AudioEchoFilterSettings : AudioFilterSettings<AudioEchoFilter>
	{
		[FloatRange(10f, 5000f, "ms", Logarithmic = true)]
		[Tooltip("Time between the echoes.\n\n" + RangeTooltip)]
		public FloatRange Delay = new FloatRange(500f);

		[FloatRange(0f, 1f)]
		[Tooltip("How loud each echo is compared to the previous one. 0 means a single echo, 1 means it never fades.\n\n" + RangeTooltip)]
		public FloatRange DecayRatio = new FloatRange(0.5f);

		[FloatRange(0f, 1f)]
		[Tooltip("Volume of the original sound.\n\n" + RangeTooltip)]
		public FloatRange DryMix = new FloatRange(1f);

		[FloatRange(0f, 1f)]
		[Tooltip("Volume of the echoes.\n\n" + RangeTooltip)]
		public FloatRange WetMix = new FloatRange(1f);

		protected override void Setup(AudioEchoFilter filter)
		{
			filter.delay = Delay.RollLogarithmic();
			filter.decayRatio = DecayRatio.Roll();
			filter.dryMix = DryMix.Roll();
			filter.wetMix = WetMix.Roll();
		}
	}

	[Serializable]
	public class AudioChorusFilterSettings : AudioFilterSettings<AudioChorusFilter>
	{
		[FloatRange(0f, 1f)]
		[Tooltip("Volume of the original sound.\n\n" + RangeTooltip)]
		public FloatRange DryMix = new FloatRange(0.5f);

		[FloatRange(0f, 1f)]
		[Tooltip("Volume of the first chorus voice.\n\n" + RangeTooltip)]
		public FloatRange WetMix1 = new FloatRange(0.5f);

		[FloatRange(0f, 1f)]
		[Tooltip("Volume of the second chorus voice.\n\n" + RangeTooltip)]
		public FloatRange WetMix2 = new FloatRange(0.5f);

		[FloatRange(0f, 1f)]
		[Tooltip("Volume of the third chorus voice.\n\n" + RangeTooltip)]
		public FloatRange WetMix3 = new FloatRange(0.5f);

		[FloatRange(0.1f, 100f, "ms")]
		[Tooltip("How late the voices are.\n\n" + RangeTooltip)]
		public FloatRange Delay = new FloatRange(40f);

		[FloatRange(0f, 20f, "Hz")]
		[Tooltip("How fast the voices drift.\n\n" + RangeTooltip)]
		public FloatRange Rate = new FloatRange(0.8f);

		[FloatRange(0f, 1f)]
		[Tooltip("How much the voices drift.\n\n" + RangeTooltip)]
		public FloatRange Depth = new FloatRange(0.03f);

		protected override void Setup(AudioChorusFilter filter)
		{
			filter.dryMix = DryMix.Roll();
			filter.wetMix1 = WetMix1.Roll();
			filter.wetMix2 = WetMix2.Roll();
			filter.wetMix3 = WetMix3.Roll();
			filter.delay = Delay.Roll();
			filter.rate = Rate.Roll();
			filter.depth = Depth.Roll();
		}
	}

	[Serializable]
	public class AudioReverbFilterSettings : AudioFilterSettings<AudioReverbFilter>
	{
		[Serializable]
		public class UserPreset
		{
			// Defaults are the same as Unity's.

			[FloatRange(-10000f, 0f, "mB")]
			[Tooltip("Volume of the original sound.\n\n" + RangeTooltip)]
			public FloatRange DryLevel = new FloatRange(0f);

			[FloatRange(-10000f, 0f, "mB")]
			[Tooltip("Volume of the room effect.\n\n" + RangeTooltip)]
			public FloatRange Room = new FloatRange(0f);

			[FloatRange(-10000f, 0f, "mB")]
			[Tooltip("Volume of the room effect at high frequencies.\n\n" + RangeTooltip)]
			public FloatRange RoomHF = new FloatRange(0f);

			[FloatRange(-10000f, 0f, "mB")]
			[Tooltip("Volume of the room effect at low frequencies.\n\n" + RangeTooltip)]
			public FloatRange RoomLF = new FloatRange(0f);

			[FloatRange(0.1f, 20f, "s")]
			[Tooltip("How long the reverb lasts.\n\n" + RangeTooltip)]
			public FloatRange DecayTime = new FloatRange(1f);

			[FloatRange(0.1f, 2f)]
			[Tooltip("How long the high frequencies last, compared to the low ones.\n\n" + RangeTooltip)]
			public FloatRange DecayHFRatio = new FloatRange(0.5f);

			[FloatRange(-10000f, 1000f, "mB")]
			[Tooltip("Volume of the early reflections.\n\n" + RangeTooltip)]
			public FloatRange ReflectionsLevel = new FloatRange(-10000f);

			[FloatRange(0f, 0.3f, "s")]
			[Tooltip("How late the early reflections are.\n\n" + RangeTooltip)]
			public FloatRange ReflectionsDelay = new FloatRange(0f);

			[FloatRange(-10000f, 2000f, "mB")]
			[Tooltip("Volume of the late reverb.\n\n" + RangeTooltip)]
			public FloatRange ReverbLevel = new FloatRange(0f);

			[FloatRange(0f, 0.1f, "s")]
			[Tooltip("How late the reverb is after the early reflections.\n\n" + RangeTooltip)]
			public FloatRange ReverbDelay = new FloatRange(0.04f);

			[FloatRange(1000f, 20000f, "Hz", Logarithmic = true)]
			[Tooltip("Which frequencies are considered high.\n\n" + RangeTooltip)]
			public FloatRange HFReference = new FloatRange(5000f);

			[FloatRange(20f, 1000f, "Hz", Logarithmic = true)]
			[Tooltip("Which frequencies are considered low.\n\n" + RangeTooltip)]
			public FloatRange LFReference = new FloatRange(250f);

			[FloatRange(0f, 100f, "%")]
			[Tooltip("Echo density of the reverb.\n\n" + RangeTooltip)]
			public FloatRange Diffusion = new FloatRange(100f);

			[FloatRange(0f, 100f, "%")]
			[Tooltip("Modal density of the reverb.\n\n" + RangeTooltip)]
			public FloatRange Density = new FloatRange(100f);
		}

		[Tooltip("What place to sound like. Select \"User\" to use your own values below.")]
		public AudioReverbPreset Preset = AudioReverbPreset.Generic;

		[Tooltip("Used only when the preset is \"User\".")]
		public UserPreset User = new UserPreset();

		protected override void Setup(AudioReverbFilter filter)
		{
			filter.reverbPreset = Preset;	// Sets all the values, unless "User".

			if (Preset != AudioReverbPreset.User)
				return;

			filter.dryLevel = User.DryLevel.Roll();
			filter.room = User.Room.Roll();
			filter.roomHF = User.RoomHF.Roll();
			filter.roomLF = User.RoomLF.Roll();
			filter.decayTime = User.DecayTime.Roll();
			filter.decayHFRatio = User.DecayHFRatio.Roll();
			filter.reflectionsLevel = User.ReflectionsLevel.Roll();
			filter.reflectionsDelay = User.ReflectionsDelay.Roll();
			filter.reverbLevel = User.ReverbLevel.Roll();
			filter.reverbDelay = User.ReverbDelay.Roll();
			filter.hfReference = User.HFReference.RollLogarithmic();
			filter.lfReference = User.LFReference.RollLogarithmic();
			filter.diffusion = User.Diffusion.Roll();
			filter.density = User.Density.Roll();
		}
	}
}
