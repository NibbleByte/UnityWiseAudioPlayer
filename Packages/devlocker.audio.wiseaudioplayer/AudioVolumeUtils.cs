using UnityEngine;

namespace DevLocker.Audio
{
	/// <summary>
	/// Helper functions to convert to and from decibels dB.
	/// </summary>
	public static class AudioVolumeUtils
	{
		/// <summary>
		/// Convert normalized 0-1 float value to decibel dB.
		/// https://discussions.unity.com/t/changing-audio-mixer-group-volume-with-ui-slider/567394/12
		///
		/// Useful when dealing with <see cref="UnityEngine.Audio.AudioMixer"/>.
		/// </summary>
		public static float FloatToDecibel(float fvalue) => Mathf.Log10(fvalue > 0.0001f ? fvalue : 0.0001f) * 20;    // 0.0001f is correct!

		/// <summary>
		/// Convert decivel dB to normalized 0-1 float value.
		/// https://discussions.unity.com/t/how-to-convert-decibel-db-number-to-audio-source-volume-number-0to1/46543/4
		/// </summary>
		public static float DecibelToFloat(float dB) => Mathf.Pow(10f, dB / 20f);

		/// <summary>
		/// Returns the current dB value or -80 db if muted.
		/// Useful in options screen.
		/// </summary>
		public static float MuteableFloatToDecibel(bool mute, float fvalue) => mute ? -80f : FloatToDecibel(fvalue);

		/// <summary>
		/// Progress of a fade with the given curve at time <paramref name="t"/> (0 to 1): 0 at the start, 1 at the end.
		/// Lerp from the start to the end volume with it. Fading out with the same curve mirrors the shape.
		///
		/// Exp1 and Log1 are cheap approximations of t^1.41 and 1 - (1-t)^1.41.
		/// </summary>
		public static float EvaluateFadeCurve(AudioFadeCurve curve, float t)
		{
			t = Mathf.Clamp01(t);

			switch (curve) {
				case AudioFadeCurve.Linear: return t;

				case AudioFadeCurve.Log3: {
					float flipped = 1f - t;
					return 1f - flipped * flipped * flipped;
				}
				case AudioFadeCurve.Sine: return Mathf.Sin(Mathf.PI * 0.5f * t);
				case AudioFadeCurve.Log1: return (3f - t) * t * 0.5f;

				case AudioFadeCurve.InvSCurve:
					return t <= 0.5f
						? Mathf.Sin(Mathf.PI * t) * 0.5f
						: 1f - Mathf.Sin(Mathf.PI * t) * 0.5f
						;
				case AudioFadeCurve.SCurve: return (1f - Mathf.Cos(Mathf.PI * t)) * 0.5f;

				case AudioFadeCurve.Exp1: return (t + 1f) * t * 0.5f;
				case AudioFadeCurve.SineRecip: return 1f - Mathf.Cos(Mathf.PI * 0.5f * t);
				case AudioFadeCurve.Exp3: return t * t * t;

				default: throw new System.ArgumentOutOfRangeException(nameof(curve), curve, null);
			}
		}
	}
}
