using System;
using System.Collections;
using UnityEngine;

namespace DevLocker.Audio
{
	/// <summary>
	/// Asset used by the <see cref="AudioPlayer"/> to play sound in a specific way, picking a conductor by its conditions.
	/// </summary>
	[CreateAssetMenu(fileName = "Unknown_AudioAsset", menuName = "Audio/Audio Player Asset")]
	public class AudioPlayerAsset : ScriptableObject
	{
		[Tooltip("Settings used when playing this asset.")]
		public AudioPlaybackSettings Settings;

		public ConditionalConductor[] Conductors;

		[Tooltip("Free-form notes about this asset.")]
		public string Comments;

		void OnValidate()
		{
			Utils.WiseSerializeReferenceValidation.ClearDuplicateReferences(this);

			Settings.OnValidate(this);

			foreach (var conductorEntry in Conductors) {
				conductorEntry.Conductor?.OnValidate(this);

				foreach(var condition in conductorEntry.Conditions) {
					condition?.OnValidate(this);
				}
			}
		}
		
	}

}
