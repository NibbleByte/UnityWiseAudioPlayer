using System.Collections.Generic;
using DevLocker.Audio.Utils;
using UnityEditor;
using UnityEngine;

namespace DevLocker.Audio.Editor
{
	[CustomPropertyDrawer(typeof(AudioPlaybackSettings))]
	public class AudioPlaybackSettingsDrawer : PropertyDrawer
	{
		private static readonly HashSet<string> s_AlwaysShown = new HashSet<string> {
			nameof(AudioPlaybackSettings.Repeat),
			nameof(AudioPlaybackSettings.OutputMixer),
			nameof(AudioPlaybackSettings.Template),
		};

		private const float BarHeight = 12f;
		private const float BarPadding = 4f;	// Above the bar. Below it, the inspector's spacing before the next property gives about the same gap.

		// Shared by all assets, resets on assembly reload.
		private static bool s_ShowAll;

		// Fields shown stay shown until the keyboard focus moves, so a field doesn't vanish while you are editing it
		// (e.g. clearing a number to type a new one). Clicking elsewhere or changing the selection moves the focus.
		private static readonly HashSet<string> s_StickyFields = new HashSet<string>();
		private static int s_StickyKeyboardControl;

		public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
		{
			float height = EditorGUIUtility.singleLineHeight;
			if (property.isExpanded) {
				height += EditorGUIUtility.standardVerticalSpacing + GetContentsHeight(property);
			}
			return height;
		}

		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			label = EditorGUI.BeginProperty(position, label, property);

			var foldoutRect = position;
			foldoutRect.height = EditorGUIUtility.singleLineHeight;
			property.isExpanded = EditorGUI.Foldout(foldoutRect, property.isExpanded, label, true);

			if (property.isExpanded) {
				var contentsRect = position;
				contentsRect.yMin = foldoutRect.yMax + EditorGUIUtility.standardVerticalSpacing;

				EditorGUI.indentLevel++;
				DrawContents(contentsRect, property);
				EditorGUI.indentLevel--;
			}

			EditorGUI.EndProperty();
		}

		/// <summary>
		/// Draws the settings without a foldout, e.g. inline in a custom editor.
		/// </summary>
		public static void DrawContentsLayout(SerializedProperty property)
		{
			Rect rect = EditorGUILayout.GetControlRect(false, GetContentsHeight(property));
			DrawContents(rect, property);
		}

		public static float GetContentsHeight(SerializedProperty property)
		{
			var fields = CollectFields(property, out bool hasHiddenFields, out bool showBar);

			float height = 0f;
			foreach (var field in fields) {
				height += EditorGUI.GetPropertyHeight(field, true) + EditorGUIUtility.standardVerticalSpacing;
			}

			if (showBar) {
				// Replace the spacing after the last field with the bar padding.
				height += BarPadding + BarHeight - EditorGUIUtility.standardVerticalSpacing;
			} else if (fields.Count > 0) {
				height -= EditorGUIUtility.standardVerticalSpacing;
			}

			return height;
		}

		public static void DrawContents(Rect position, SerializedProperty property)
		{
			var fields = CollectFields(property, out bool hasHiddenFields, out bool showBar);

			Rect rect = position;
			foreach (var field in fields) {
				rect.height = EditorGUI.GetPropertyHeight(field, true);
				EditorGUI.PropertyField(rect, field, true);
				rect.y += rect.height + EditorGUIUtility.standardVerticalSpacing;
			}

			if (showBar) {
				rect.y += BarPadding - EditorGUIUtility.standardVerticalSpacing;
				rect.height = BarHeight;
				rect = EditorGUI.IndentedRect(rect);

				var content = s_ShowAll
					? new GUIContent("\u25B2", "Show only the settings in use.")
					: new GUIContent("\u25BC", "Show all settings.")
					;

				if (GUI.Button(rect, content, BarStyle)) {
					s_ShowAll = !s_ShowAll;
					GUIUtility.keyboardControl = 0;
				}
			}
		}

		private static GUIStyle s_BarStyle;
		private static GUIStyle BarStyle => s_BarStyle ??= new GUIStyle(EditorStyles.miniButton) {
			fontSize = 8,
			fixedHeight = BarHeight,
			padding = new RectOffset(),
			margin = new RectOffset(),
			alignment = TextAnchor.MiddleCenter,
		};

		private static List<SerializedProperty> CollectFields(SerializedProperty property, out bool hasHiddenFields, out bool showBar)
		{
			if (s_StickyKeyboardControl != GUIUtility.keyboardControl) {
				s_StickyKeyboardControl = GUIUtility.keyboardControl;
				s_StickyFields.Clear();
			}

			var fields = new List<SerializedProperty>();
			bool anyHidden = false;
			bool multipleTargets = property.serializedObject.isEditingMultipleObjects;
			int targetId = property.serializedObject.targetObject ? property.serializedObject.targetObject.GetInstanceID() : 0;

			SerializedProperty child = property.Copy();
			SerializedProperty end = property.GetEndProperty();

			if (child.NextVisible(true)) {
				while (!SerializedProperty.EqualContents(child, end)) {

					string stickyKey = targetId + ":" + child.propertyPath;
					bool inUse = s_AlwaysShown.Contains(child.name) || s_StickyFields.Contains(stickyKey) || !IsDefaultValue(child);
					if (inUse) {
						s_StickyFields.Add(stickyKey);
					} else {
						anyHidden = true;
					}

					if (inUse || s_ShowAll || multipleTargets) {
						fields.Add(child.Copy());
					}

					if (!child.NextVisible(false))
						break;
				}
			}

			hasHiddenFields = anyHidden;
			showBar = hasHiddenFields && !multipleTargets;
			return fields;
		}

		private static bool IsDefaultValue(SerializedProperty property)
		{
			// Different values among multiple targets - something is set.
			if (property.hasMultipleDifferentValues)
				return false;

			switch (property.propertyType) {
				case SerializedPropertyType.ManagedReference:
					return property.managedReferenceValue == null;

				case SerializedPropertyType.ObjectReference:
					// A missing (broken) reference has an instance id but no object - show it.
					return property.objectReferenceValue == null && property.objectReferenceInstanceIDValue == 0;

				case SerializedPropertyType.Integer:
				case SerializedPropertyType.LayerMask:
				case SerializedPropertyType.Character:
					return property.longValue == 0;

				case SerializedPropertyType.Enum:
					return property.intValue == 0;

				case SerializedPropertyType.Boolean:
					return !property.boolValue;

				case SerializedPropertyType.Float:
					return property.doubleValue == 0;

				case SerializedPropertyType.String:
					return string.IsNullOrEmpty(property.stringValue);

				case SerializedPropertyType.Generic:
					if (property.isArray)
						return property.arraySize == 0;

					// Struct or class - default if all its fields are.
					SerializedProperty child = property.Copy();
					SerializedProperty end = property.GetEndProperty();
					if (child.NextVisible(true)) {
						while (!SerializedProperty.EqualContents(child, end)) {
							if (!IsDefaultValue(child))
								return false;

							if (!child.NextVisible(false))
								break;
						}
					}
					return true;

				default:
					// Vectors, colors, curves... Treat as in use, so they are never hidden by mistake.
					return false;
			}
		}
	}

	[CustomPropertyDrawer(typeof(AudioPlaybackSettings.RepeatSettings))]
	public class RepeatOptionsDrawer : PropertyDrawer
	{
		public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
		{
			var modeProp = property.FindPropertyRelative(nameof(AudioPlaybackSettings.RepeatSettings.Mode));
			var modeType = (AudioPlaybackSettings.RepeatMode)modeProp.intValue;

			if (modeType != AudioPlaybackSettings.RepeatMode.LoopWithInterval) {
				return EditorGUIUtility.singleLineHeight;
			}

			return EditorGUIUtility.singleLineHeight * 2 + EditorGUIUtility.standardVerticalSpacing;
		}

		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			label = EditorGUI.BeginProperty(position, label, property);

			position = EditorGUI.PrefixLabel(position, GUIUtility.GetControlID(FocusType.Passive), label);

			var modeProp = property.FindPropertyRelative(nameof(AudioPlaybackSettings.RepeatSettings.Mode));
			var modeType = (AudioPlaybackSettings.RepeatMode)modeProp.intValue;

			var patternRect = position;
			patternRect.height = EditorGUIUtility.singleLineHeight;
			EditorGUI.PropertyField(patternRect, modeProp, GUIContent.none);

			if (modeType == AudioPlaybackSettings.RepeatMode.LoopWithInterval) {
				var intervalLineRect = position;
				intervalLineRect.y = position.y + position.height - EditorGUIUtility.singleLineHeight;
				intervalLineRect.height = EditorGUIUtility.singleLineHeight;

				float padding = 6f;
				Rect minValue = intervalLineRect;
				minValue.width = intervalLineRect.width / 2 - padding;

				Rect maxValue = intervalLineRect;
				maxValue.width = intervalLineRect.width / 2;
				maxValue.x += intervalLineRect.width / 2;
				float oldLabelWidth = EditorGUIUtility.labelWidth;
				EditorGUIUtility.labelWidth = 30f;
				EditorGUI.PropertyField(minValue, property.FindPropertyRelative(nameof(AudioPlaybackSettings.RepeatSettings.MinSeconds)), new GUIContent("Min"));
				EditorGUI.PropertyField(maxValue, property.FindPropertyRelative(nameof(AudioPlaybackSettings.RepeatSettings.MaxSeconds)), new GUIContent("Max"));
				EditorGUIUtility.labelWidth = oldLabelWidth;
			}

			EditorGUI.EndProperty();
		}
	}

	[CustomPropertyDrawer(typeof(AudioPlaybackSettings.FadeSettings))]
	public class FadeSettingsDrawer : PropertyDrawer
	{
		public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => EditorGUIUtility.singleLineHeight;

		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			label = EditorGUI.BeginProperty(position, label, property);

			position = EditorGUI.PrefixLabel(position, GUIUtility.GetControlID(FocusType.Passive), label);

			int indentLevel = EditorGUI.indentLevel;
			EditorGUI.indentLevel = 0;

			var durationProp = property.FindPropertyRelative(nameof(AudioPlaybackSettings.FadeSettings.Duration));
			var curveProp = property.FindPropertyRelative(nameof(AudioPlaybackSettings.FadeSettings.Curve));

			const float spacing = 4f;
			Rect durationRect = position;
			durationRect.width = (position.width - spacing) * 0.4f;

			Rect curveRect = position;
			curveRect.xMin = durationRect.xMax + spacing;

			EditorGUI.PropertyField(durationRect, durationProp, GUIContent.none);

			// The curve doesn't matter without a duration.
			using (new EditorGUI.DisabledScope(durationProp.floatValue <= 0f && !durationProp.hasMultipleDifferentValues)) {
				EditorGUI.PropertyField(curveRect, curveProp, GUIContent.none);
			}

			EditorGUI.indentLevel = indentLevel;

			EditorGUI.EndProperty();
		}
	}

	[CustomPropertyDrawer(typeof(AudioCondition))]
	public class AudioConditionDrawer : WiseSerializeReferenceBasePropertyDrawerCOPY
	{
		protected override string FormatDisplayedTypeName(string typeName)
		{
			return base.FormatDisplayedTypeName(typeName)
				.Replace("Condition", "")
				.Replace("_", " ")
				;
		}
	}

	[CustomPropertyDrawer(typeof(AudioConductor))]
	public class AudioConductorDrawer : WiseSerializeReferenceBasePropertyDrawerCOPY
	{
		protected override string FormatDisplayedTypeName(string typeName)
		{
			return base.FormatDisplayedTypeName(typeName)
				.Replace("Conductor", "")
				.Replace("_", " ")
				;
		}
	}

	[CustomPropertyDrawer(typeof(AudioFilterSettings))]
	public class AudioFilterSettingsDrawer : WiseSerializeReferenceBasePropertyDrawerCOPY
	{
		protected override string FormatDisplayedTypeName(string typeName)
		{
			typeName = base.FormatDisplayedTypeName(typeName)
				.Replace("Settings", "")
				.Replace("Filter", "")
				.Replace("_", " ")
				.Trim()
				;

			// The Unity filters start with "Audio".
			return typeName.StartsWith("Audio ") ? typeName.Substring("Audio ".Length) : typeName;
		}
	}

	[CustomPropertyDrawer(typeof(AudioInterrupter))]
	public class AudioInterrupterDrawer : WiseSerializeReferenceBasePropertyDrawerCOPY
	{
		protected override string FormatDisplayedTypeName(string typeName)
		{
			return base.FormatDisplayedTypeName(typeName)
				.Replace("Interrupters", "")
				.Replace("Interrupter", "")
				.Replace("_", " ")
				;
		}
	}
}
