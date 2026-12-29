<img src="https://raw.githubusercontent.com/NibbleByte/UnityWiseAudioPlayer/refs/heads/master/Docs/PublishImages/Icon-160.png" width="160" align="right">

# Wise Audio Player
Simple audio framework that replaces the traditional Unity AudioSource component with a similar one that offers more features and customization.

## Why
The Unity [AudioSource](https://docs.unity3d.com/6000.5/Documentation/ScriptReference/AudioSource.html) component is very limited, and when you want to change a sound you have to hunt down all the prefabs and scenes that reference the old one. To remedy this, Unity added the [AudioRandomContainer](https://docs.unity3d.com/6000.5/Documentation/Manual/AudioRandomContainer-UI.html), which acts as an audio proxy asset that can hold a list of sounds played in a given pattern. Sadly, the UI is terrible and it doesn't give you much flexibility.

You can find a lot of audio manager and toolkit alternatives that solve these issues by placing all sound definitions in a centralized database (prefab or scriptable object) and then playing them by name string. This approach has some disadvantages:
* Having all sound definitions in one place causes conflicts when collaborating
* All sounds get loaded into memory along with the database (prefab or scriptable object)
* It needs a custom editor UI to browse and manage the sounds list, which is usually clunky
* Using strings to refer to audio assets goes against the Unity way of doing things

To avoid these disadvantages, an audio framework needs to decentralize the sound definitions into separate asset files and just use references to them directly. This is exactly what **Wise Audio Player** does.

Studios often write their own wrapper around AudioSource like this one, reinventing the wheel. Now you can just use this plugin instead.

## Usage
This audio framework revolves around the `AudioPlayer` component and the `AudioPlayerAsset` scriptable object.

### AudioPlayer
![AudioPlayer component](https://raw.githubusercontent.com/NibbleByte/UnityWiseAudioPlayer/refs/heads/master/Docs/Screenshots/AudioSourcePlayerShot.png)

Replace all your Unity `AudioSource` components with `AudioPlayer`, which gives you a similar interface to use. One important difference is that you can specify an `AudioPlayerAsset` instead of an `AudioClip` to use.

`AudioPlayer` doesn't include all of the `AudioSource`'s details and curves. Instead, you can specify an `AudioSource` template prefab to copy the details from, giving you an easy way to reuse them.

A player can play multiple sounds at the same time, each on its own `AudioSource`. "Sources Pool Mode" sets where these sources are created: on the player object, on a child object, or in a global pool. Sounds on the player object or its child stop immediately when it is disabled or destroyed. Sounds in the global pool are allowed to finish when the player is destroyed (looping sounds are still stopped).

With the global pool, "Keep Playing When Disabled For Global Pool" (on by default) decides what happens when the player gets disabled or its object becomes inactive. If set, all sounds keep playing, including the looping ones, and you can even play new sounds on the disabled player. You can still stop, pause and fade them as usual. When the player is enabled again, "Play On Enable" is skipped if the same looping sound is still playing. If not set, looping sounds are stopped, the rest are left to finish, and playing new sounds is refused with a warning, like in the other pool modes.

"Interruption Fade Duration" is used when sounds are stopped, paused or unpaused, to give them a nice fade. 

Make sure all your sounds are played through the `AudioPlayer` component or API so they're visible in the `Audio Monitor` debugging tool.

### AudioPlayerAsset
![AudioPlayerAsset scriptable object](https://raw.githubusercontent.com/NibbleByte/UnityWiseAudioPlayer/refs/heads/master/Docs/Screenshots/AudioPlayerAssetShot.png)

The `AudioPlayerAsset` serves as an audio proxy that lets you easily change what sounds should be played. Having sound definitions spread out across separate asset files makes collaborating much easier, and managing them is done through the well-known Unity Project window interface. Your programmers can link the asset in the right prefab, while your sound designer can tweak the asset itself without knowing exactly where it's played from.

When the asset is played, its settings (repeat, interrupter, delay, output mixer, template, priority, tags and limit group) override the ones on the `AudioPlayer`.

The asset offers you a list of `Conductors`. Each conductor has conditions that check whether it should be played, and only the first one whose conditions all pass is used. Conductors decide what to play and how, once the player is triggered. The framework comes with conductors that cover most use cases, but if you need custom behaviour you can always extend them and make your own conductor type. Check the sample scene showcasing all conductor types. Here are the most notable conductor types:
- `PlayCollectionAudioConductor` - plays a sound picked from a list. Can play them in sequential, shuffle, or random order.
- `PlayPitchSequenceConductor` - plays the same sound every time, but changes the pitch according to your settings.
- `PlayByCurveAudioConductor` - plays a sound while a curve drives its volume or pitch, following the playback progress or a time set from code.
- `IntroThenLoopConductor` - plays an intro sound then loops another. Useful for music.
- `LoopSequenceOverlappingConductor` - loops sounds from a list by overlapping them (starts playing the next one before the last one finishes).

![Conductor Examples](https://raw.githubusercontent.com/NibbleByte/UnityWiseAudioPlayer/refs/heads/master/Docs/Screenshots/ConductorsShots.png)

![Conductor Examples](https://raw.githubusercontent.com/NibbleByte/UnityWiseAudioPlayer/refs/heads/master/Docs/Screenshots/ConductorFiltersShot.png)

Some conductors need to persist their state in order to work correctly. Example: `PlayPitchSequenceConductor` needs to store which pitch was last used. These conductors have a "State Scope" setting that decides whether this state is kept per audio player (each player has its own) or per asset (shared by all players). For example, should the pitch go up no matter which barrel you hit, or should each barrel (player) track its own pitch sequence? Each conductor in the asset keeps its own state.

### Filters
Each conductor in the list can have "Filters" that change how it sounds. The values are ranges, picked at random every time the conductor starts, so repeated sounds don't feel the same. Set the same min and max for a fixed value. All the Unity audio filters are available:
- `AudioLowPassFilterSettings` - removes the high frequencies, so the sound gets muffled.
- `AudioHighPassFilterSettings` - removes the low frequencies, so the sound gets thinner.
- `AudioEchoFilterSettings` - repeats the sound with a delay.
- `AudioDistortionFilterSettings` - makes the sound rough, like coming from a broken radio.
- `AudioChorusFilterSettings` - makes the sound like many slightly different copies playing together.
- `AudioReverbFilterSettings` - makes the sound like it is played in a specific place, e.g. a cave or a hallway.

Filters are applied in the order of the list, one of each type. They work only if the player uses the global pool as "Sources Pool Mode".

You can also have filter components on the template. They are applied first, and the conductor's filters after them. If both have the same type, the conductor's one is used instead. The only exception is a template with a low-pass filter that muffles the sound with distance (using a cutoff curve) - the stronger of the two is used, so distant sounds are still muffled.

To use your own filter component (one with `OnAudioFilterRead()`), extend `AudioFilterSettings<T>` and set the component's values. Name it after the component, with "Settings" at the end. Set all of them every time, because the components are reused:

```csharp
[Serializable]
public class RadioFilterSettings : AudioFilterSettings<RadioFilter>
{
	[FloatRange(0f, 1f)]
	public FloatRange Noise = new FloatRange(0.2f);

	protected override void Setup(RadioFilter filter)
	{
		filter.Noise = Noise.Roll();
	}
}
```

### Interrupters and tags
When an asset is played, its "Interrupter" can stop other sounds that are already playing (or waiting for their delay). It runs immediately, before the asset's delay. For example, a new music track can stop the old one. Leave it empty to not interrupt anything. These interrupters come with the framework:
- `StopAllInterrupter` - stops all other sounds.
- `StopSameAssetInterrupter` - stops other sounds started by the same asset, so it doesn't overlap with itself.
- `StopByTagsInterrupter` - stops sounds whose asset has any of the listed tags.
- `StopByMixerInterrupter` - stops sounds routed to any of the given output mixer groups or their child groups.
- `LimitInstancesInterrupter` - limits how many instances can play at the same time by dropping the oldest ones, counting only sounds started by the same asset.
- `MultipleInterrupters` - runs several interrupters in order.

Their "Scope" setting decides where to look for sounds to stop: "Per Player Object" (only on the player starting the sound) or "Global" (on all active players).

If you need custom behaviour, extend `AudioInterrupter` and make your own interrupter type.


Tags are `AudioTag` assets (create them from "Create / Audio / Audio Tag") that you assign to an `AudioPlayerAsset` to group its sounds, e.g. "Music", "UI" or "Outdoor".

### Limiting instances
To limit how many instances of a single asset can play at the same time, use the `LimitInstancesInterrupter` (drops the oldest one) or add `LimitInstancesCondition` to the conductor's conditions (refuses the new one).

To share one limit between many assets, create an `AudioLimitGroup` asset (from "Create / Audio / Audio Limit Group") and link it in the "Limit Group" setting of each one. For example, at most 6 explosion sounds at the same time, no matter which ones. The group decides how many sounds can play, and its "Scope" whether to count them per player object or globally, on all active players together. It is checked right after the asset's interrupter.

When the group is full, the sound with the lowest "Priority" is dropped, even if that is the new one. If several sounds share the lowest priority, "When Equal Priority" decides whether to drop the oldest or the newest of them (which may again be the new one).

Dropped sounds are stopped, or don't play at all if they are new. Repeating sounds are muted instead: they keep running silently and fade back in when there is room for them again. For example, with a limit of 3 burning fires, putting one out brings back a muted one. This works the same for `AudioLimitGroup` and `LimitInstancesInterrupter`, and their "Fade Out" setting is used for stopping, muting and unmuting. With `LimitInstancesCondition`, repeating sounds wait for a free slot and start from the beginning instead. Conductors that loop on their own, without using the "Repeat" setting, are stopped like any other sound.

"Priority" goes from -128 to 128, where 0 is normal and higher is more important. It is also applied to the `AudioSource`, so Unity knows which sounds to mute first when it runs out of real voices. Note that the `AudioSource` priority scale is reversed (0 is the most important), but the conversion is done for you.

### Playing conductors from code
You don't have to use an `AudioPlayerAsset` to play conductors. If you'd rather keep them in your own assets and pick which one to play yourself, call `AudioPlayer.PlayConductor()` with your own `AudioPlaybackSettings` - the same settings the `AudioPlayerAsset` has. Pass the asset holding the conductors as well, so their state and the `StopSameAssetInterrupter` interrupter work per asset.

```csharp
[CreateAssetMenu]
public class CharacterSounds : ScriptableObject
{
	public AudioPlaybackSettings Settings;

	public PlayCollectionAudioConductor Footsteps;
	public PlayCollectionAudioConductor FootstepsOnGrass;

	public AudioPlayback PlayFootstep(AudioPlayer player, bool onGrass)
	{
		return player.PlayConductor(Settings, onGrass ? FootstepsOnGrass : Footsteps, this);
	}

	void OnValidate()
	{
		Settings.OnValidate(this);
		Footsteps?.OnValidate(this);
		FootstepsOnGrass?.OnValidate(this);
	}
}
```

The playing conductor uses only the provided settings - the player's own template, output mixer and repeat settings are ignored.

### Audio Monitor
![Audio Monitor editor window](https://raw.githubusercontent.com/NibbleByte/UnityWiseAudioPlayer/refs/heads/master/Docs/Screenshots/AudioMonitorShot.png)

As the project grows you'll need to debug the played sounds at some point. You can use the "Audio Monitor" editor window, found at "Window / Audio / Wise Audio Monitor" in the menu. It shows what sounds were played, when, by whom, distance to the listener, and other details.

## Installation
* [Asset Store](https://u3d.as/4aZe)
* [OpenUPM](https://openupm.com/packages/devlocker.audio.wiseaudioplayer) support:
```
npm install -g openupm-cli
openupm add devlocker.audio.wiseaudioplayer
```
[![openupm](https://img.shields.io/npm/v/devlocker.audio.wiseaudioplayer?label=openupm&registry_uri=https://package.openupm.com)](https://openupm.com/packages/devlocker.audio.wiseaudioplayer/)

* GitHub UPM package - merge this into your `Packages/manifest.json`
```
{
  "dependencies": {
    "devlocker.audio.wiseaudioplayer": "https://github.com/NibbleByte/UnityWiseAudioPlayer.git#upm"
}
```
