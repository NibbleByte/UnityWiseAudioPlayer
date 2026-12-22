using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Serialization;

namespace DevLocker.Audio.Playback
{
	#region Timing Predicates

	[Serializable]
	public class CooldownCondition : AudioCondition
	{
		[Tooltip("Minimum seconds since this player last started any sound.")]
		public float CooldownSeconds = 0.1f;

		public override bool IsAllowed(object context, AudioPlayback playback)
		{
			if (Time.unscaledTime - playback.Player.LastPlayTimeUnscaled > CooldownSeconds) {
				return true;
			}

			return false;
		}
	}

	#endregion

	#region Playing Predicates

	/// <summary>
	/// Limits how many instances of the same asset can play at the same time by refusing the new one.
	/// To stop the oldest one instead, use <see cref="LimitInstancesInterrupter"/>.
	/// To share a limit between different assets, use <see cref="AudioLimitGroup"/>.
	/// </summary>
	[Serializable]
	public class LimitInstancesCondition : AudioCondition
	{
		[Min(1)]
		[Tooltip("How many instances of this asset can play at the same time. If that many are already playing, the new one is not allowed.\n\n" +
			"Repeating sounds are not refused, they wait for a free slot instead.\n\n" +
			"Other ways to limit instances:\n" +
			" > \"Limit Instances\" interrupter - counts only the same asset, stops the oldest one.\n" +
			" > Audio Limit Group - an asset linked in the settings, shares one limit between different assets.")]
		public int MaxInstances = 1;

		[Tooltip("Where to count the instances:\n" +
			" > Per Player Object - only on the player starting this sound, so each player has its own limit.\n" +
			" > Global - on all active players together.")]
		[FormerlySerializedAs("AllPlayers")]
		public AudioPlayerScope Scope;

		public override bool IsAllowed(object context, AudioPlayback playback)
		{
			if (playback.ConductorAsset == null) {
				Debug.LogWarning($"Trying to limit audio instances, but no valid conductor asset was used.", playback.Player);
				return true;
			}

			// Skip the waiting ones, or repeating sounds waiting for a free slot would block each other forever.
			return AudioPlayer.CountOtherInstances(playback, null, Scope, includeWaiting: false, out _) < MaxInstances;
		}
	}

	#endregion

	#region Comparing Predicades

	public enum ComparisonType
	{
		Equal,
		NotEqual,
		Less,
		LessOrEqual,
		Greater,
		GreaterOrEqual,
	}

	[Serializable]
	public class CompareInt : AudioCondition
	{
		[Tooltip("Key name to get the value from the context")]
		public string KeyName;
		public ComparisonType Comparison;
		[Tooltip("The right-hand side value")]
		public int Value;

		public override bool IsAllowed(object context, AudioPlayback playback)
		{
			var values = context as IValuesContainer;
			if (values == null) {
				Debug.LogError($"Context {context} is not of expected {nameof(IValuesContainer)}", context as UnityEngine.Object);
				return false;
			}

			if (values.TryGetInt(KeyName, out int value)) {

				return Comparison switch {
					ComparisonType.Equal => value == Value,
					ComparisonType.NotEqual => value != Value,
					ComparisonType.Less => value < Value,
					ComparisonType.LessOrEqual => value <= Value,
					ComparisonType.Greater => value > Value,
					ComparisonType.GreaterOrEqual => value >= Value,
					_ => throw new NotImplementedException(),
				};
			}

			Debug.LogWarning($"Context {context} has value \"{KeyName}\" with unexpected type.", context as UnityEngine.Object);
			return false;
		}
	}

	[Serializable]
	public class CompareFloat : AudioCondition
	{
		[Tooltip("Key name to get the value from the context")]
		public string KeyName;
		public ComparisonType Comparison;
		[Tooltip("The right-hand side value")]
		public float Value;

		public override bool IsAllowed(object context, AudioPlayback playback)
		{
			var values = context as IValuesContainer;
			if (values == null) {
				Debug.LogError($"Context {context} is not of expected {nameof(IValuesContainer)}", context as UnityEngine.Object);
				return false;
			}

			if (values.TryGetFloat(KeyName, out float value)) {

				return Comparison switch {
					ComparisonType.Equal => Mathf.Approximately(value, Value),
					ComparisonType.NotEqual => !Mathf.Approximately(value, Value),
					ComparisonType.Less => value < Value,
					ComparisonType.LessOrEqual => value < Value || Mathf.Approximately(value, Value),
					ComparisonType.Greater => value > Value,
					ComparisonType.GreaterOrEqual => value > Value || Mathf.Approximately(value, Value),
					_ => throw new NotImplementedException(),
				};
			}

			Debug.LogWarning($"Context {context} has value \"{KeyName}\" with unexpected type.", context as UnityEngine.Object);
			return false;
		}
	}

	[Serializable]
	public class CompareBool : AudioCondition
	{
		[Tooltip("Key name to get the value from the context")]
		public string KeyName;
		[Tooltip("Check if the boolean context value equals this one")]
		public bool Value;

		public override bool IsAllowed(object context, AudioPlayback playback)
		{
			var values = context as IValuesContainer;
			if (values == null) {
				Debug.LogError($"Context {context} is not of expected {nameof(IValuesContainer)}", context as UnityEngine.Object);
				return false;
			}

			if (values.TryGetBool(KeyName, out bool value)) {
				return value == Value;
			}

			Debug.LogWarning($"Context {context} has value \"{KeyName}\" with unexpected type.", context as UnityEngine.Object);
			return false;
		}
	}

	[Serializable]
	public class CompareString : AudioCondition
	{
		public enum StringCompareType
		{
			ExactMatch,
			Contains,
			ContainsAnyWord,
			ContainsAllWords,
		}

		[Tooltip("Key name to get the value from the context")]
		public string KeyName;
		public StringCompareType Comparison;
		public bool CaseSensitive = false;
		[Tooltip("Compare the context string against this value.")]
		public string Value;

		[Tooltip("Allow only if result is false, i.e. negative comparison.")]
		public bool NegateResult;


		public override bool IsAllowed(object context, AudioPlayback playback)
		{
			var values = context as IValuesContainer;
			if (values == null) {
				Debug.LogError($"Context {context} is not of expected {nameof(IValuesContainer)}", context as UnityEngine.Object);
				return false;
			}

			if (values.TryGetString(KeyName, out string value)) {
				if (value == null)
					return false;

				var stringComparison = CaseSensitive ? System.StringComparison.Ordinal : System.StringComparison.OrdinalIgnoreCase;

				bool result = Comparison switch {
					StringCompareType.ExactMatch => value.Equals(Value, stringComparison),
					StringCompareType.Contains => value.Contains(Value, stringComparison),
					StringCompareType.ContainsAnyWord => Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(word => value.Contains(word, stringComparison)),
					StringCompareType.ContainsAllWords => Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => value.Contains(word, stringComparison)),
					_ => throw new NotImplementedException(),
				};

				return NegateResult ? !result : result;
			}

			Debug.LogWarning($"Context {context} has value \"{KeyName}\" with unexpected type.", context as UnityEngine.Object);
			return false;
		}
	}

	[Serializable]
	public class CompareAssetReferences : AudioCondition
	{
		[Tooltip("Key name to get the value from the context")]
		public string KeyName;
		[Tooltip("Check if the reference context value is any one from the list")]
		public List<UnityEngine.Object> Reference;

		[Tooltip("Allow only if result is false, i.e. negative comparison.")]
		public bool NegateResult;

		public override bool IsAllowed(object context, AudioPlayback playback)
		{
			var values = context as IValuesContainer;
			if (values == null) {
				Debug.LogError($"Context {context} is not of expected {nameof(IValuesContainer)}", context as UnityEngine.Object);
				return false;
			}

			if (values.TryGetValue(KeyName, out object objValue) && objValue is UnityEngine.Object reference) {
				bool result = Reference.Contains(reference);
				return NegateResult ? !result : result;
			}

			Debug.LogWarning($"Context {context} has value \"{KeyName}\" with unexpected type.", context as UnityEngine.Object);
			return false;
		}
	}

	#endregion

	#region Logical Predicates

	[Serializable]
	public class Logical_OR : AudioCondition
	{
		[SerializeReference]
		[FormerlySerializedAs("OrFilters")]
		public List<AudioCondition> OrConditions;

		public override bool IsAllowed(object context, AudioPlayback playback) => OrConditions.Any(condition => condition.IsAllowed(context, playback));
	}

	[Serializable]
	public class Logical_AND : AudioCondition
	{
		[SerializeReference]
		[FormerlySerializedAs("AndFilters")]
		public List<AudioCondition> AndConditions;

		public override bool IsAllowed(object context, AudioPlayback playback) => AndConditions.All(condition => condition.IsAllowed(context, playback));
	}

	[Serializable]
	public class Logical_NOT : AudioCondition
	{
		[SerializeReference]
		[FormerlySerializedAs("NotFilter")]
		public AudioCondition NotCondition;

		public override bool IsAllowed(object context, AudioPlayback playback) => !NotCondition.IsAllowed(context, playback);
	}

	#endregion

	#region Basic Context

	/// <summary>
	/// Your audio context can implement this to be compatible with some of the basic conditions.
	/// </summary>
	public interface IValuesContainer
	{
		bool TryGetValue(string key, out object value);
	}

	/// <summary>
	/// Use this as your audio context so it is compatible with some of the basic conditions.
	/// </summary>
	public class DictionaryContext : Dictionary<string, object>, IValuesContainer
	{
		#region Helpers

		public static DictionaryContext Create(string key1, object value1) => new DictionaryContext {
			{ key1, value1 }
		};

		public static DictionaryContext Create(string key1, object value1, string key2, object value2) => new DictionaryContext {
			{ key1, value1 },
			{ key2, value2 },
		};

		public static DictionaryContext Create(string key1, object value1, string key2, object value2, string key3, object value3) => new DictionaryContext {
			{ key1, value1 },
			{ key2, value2 },
			{ key3, value3 },
		};

		public static DictionaryContext Create(string key1, object value1, string key2, object value2, string key3, object value3, string key4, object value4) => new DictionaryContext {
			{ key1, value1 },
			{ key2, value2 },
			{ key3, value3 },
			{ key4, value4 },
		};

		public static DictionaryContext Create(string key1, object value1, string key2, object value2, string key3, object value3, string key4, object value4, string key5, object value5) => new DictionaryContext {
			{ key1, value1 },
			{ key2, value2 },
			{ key3, value3 },
			{ key4, value4 },
			{ key5, value5 },
		};

		public static DictionaryContext Create(string key1, object value1, string key2, object value2, string key3, object value3, string key4, object value4, string key5, object value5, string key6, object value6) => new DictionaryContext {
			{ key1, value1 },
			{ key2, value2 },
			{ key3, value3 },
			{ key4, value4 },
			{ key5, value5 },
			{ key6, value6 },
		};

		#endregion

	}

	public static class ValuesContainerExtensions
	{
		public static bool TryGetFloat(this IValuesContainer values, string key, out float value)
		{
			if (values.TryGetValue(key, out object objValue)) {
				value = Convert.ToSingle(objValue);
				return true;
			} else {
				value = 0f;
				return false;
			}
		}

		public static bool TryGetInt(this IValuesContainer values, string key, out int value)
		{
			if (values.TryGetValue(key, out object objValue)) {
				value = Convert.ToInt32(objValue);
				return true;
			} else {
				value = 0;
				return false;
			}
		}

		public static bool TryGetDouble(this IValuesContainer values, string key, out double value)
		{
			if (values.TryGetValue(key, out object objValue)) {
				value = Convert.ToDouble(objValue);
				return true;
			} else {
				value = 0;
				return false;
			}
		}

		public static bool TryGetString(this IValuesContainer values, string key, out string value)
		{
			if (values.TryGetValue(key, out object objValue)) {
				value = (string) objValue;
				return true;
			} else {
				value = "";
				return false;
			}
		}

		public static bool TryGetBool(this IValuesContainer values, string key, out bool value)
		{
			if (values.TryGetValue(key, out object objValue)) {
				value = Convert.ToBoolean(objValue);
				return true;
			} else {
				value = false;
				return false;
			}
		}

		public static bool TryGetValue<T>(this IValuesContainer values, string key, out T value)
		{
			if (values.TryGetValue(key, out object objValue)) {
				value = (T) objValue;
				return true;
			} else {
				value = default;
				return false;
			}
		}
	}

	#endregion
}
