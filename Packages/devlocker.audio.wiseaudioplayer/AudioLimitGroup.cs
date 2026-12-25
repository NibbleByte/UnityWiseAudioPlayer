using UnityEngine;


namespace DevLocker.Audio
{
	/// <summary>
	/// Limits how many sounds of the group can play at the same time.
	/// When the limit is reached, the sound with the lowest <see cref="AudioPlaybackSettings.Priority"/> is dropped, which may be the new one.
	/// Dropped sounds are stopped. Repeating ones are muted instead and fade back in when there is room for them again.
	/// Assets join the group by linking it in their <see cref="AudioPlaybackSettings.LimitGroup"/>, so they all share the same limit.
	///
	/// To limit only the instances of a single asset, use <see cref="Playback.LimitInstancesInterrupter"/> or <see cref="Playback.LimitInstancesCondition"/>.
	/// </summary>
	[CreateAssetMenu(fileName = "Unknown_AudioLimitGroup", menuName = "Audio/Audio Limit Group")]
	public class AudioLimitGroup : ScriptableObject
	{
		public enum EqualPriorityAction
		{
			DropOldest = 0,
			DropNewest = 1,
		}

		[Min(1)]
		[Tooltip("How many sounds of this group can play at the same time, no matter which assets they come from.\n\n" +
			"Other ways to limit instances:\n" +
			" > \"Limit Instances\" interrupter - counts only the same asset, drops the oldest one.\n" +
			" > \"Limit Instances\" condition - counts only the same asset, doesn't play the new one.")]
		public int MaxInstances = 1;

		[Tooltip("Where to count the sounds:\n" +
			" > Per Player Object - only on the player starting the sound, so each player has its own limit.\n" +
			" > Global - on all active players together.")]
		public AudioPlayerScope Scope = AudioPlayerScope.Global;

		[Tooltip("When the limit is reached, the sound with the lowest priority is dropped, which may be the new one. " +
			"If several share the lowest priority, this decides which of them to drop:\n\n" +
			" > Drop Oldest - the one that started first.\n" +
			" > Drop Newest - the one that started last. If the new sound is one of them, it doesn't play.\n\n" +
			"Dropped sounds are stopped, or never play if new. Repeating ones are muted instead and fade back in when there is room for them again.")]
		public EqualPriorityAction WhenEqualPriority = EqualPriorityAction.DropOldest;

		[Tooltip("Seconds to fade out the sounds over the limit, and the shape of the fade. 0 is instant.\n\n" +
			"Repeating sounds use it both when they get muted and when they come back.")]
		public AudioPlaybackSettings.FadeSettings FadeOut = new AudioPlaybackSettings.FadeSettings(0.03f);	// Short, just to avoid clicks.

		[Tooltip("Free-form notes about this group.")]
		[TextArea]
		public string Comments;

		void OnValidate()
		{
			FadeOut.OnValidate(this);
		}
	}
}
