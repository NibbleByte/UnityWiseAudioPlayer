#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
#endif

using UnityEngine;


namespace DevLocker.Audio.Utils
{
	/// <summary>
	/// By default [SerializeReference] fields display empty data with no UI to populate it, so you can't do anything with it.
	/// Use this attribute next to [SerializeReference] to have a "+" button drawn next to the field.
	/// Pressing it will ask you to select the type to be instantiated - any class that inherits or implements the target field type.
	///
	/// If you want to customize the drawer or have this behaviour everywhere, not just the given field (per type, not per field)
	/// have a property drawer editor that inherits <see cref="WiseSerializeReferenceBasePropertyDrawer"/>
	///
	/// ===== Example =====
	/// [SerializeReference]
	/// [WiseSerializeReferenceDrawer]
	/// public MyClass SomeField;
	///
	/// !!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!
	/// IMPORTANT: if you use [SerializeReference] with lists and you want to avoid duplicated references to the same instance,
	///			   use the <see cref="WiseSerializeReferenceValidation.ClearDuplicateReferences(UnityEngine.Object)"/> in your OnValidate() function!
	///	!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!
	///
	/// By default, available types are shown in a searchable dropdown window (like the "Add Component" one).
	/// Pass "useGenericMenu: true" in the attribute's constructor to use the classic context menu instead.
	///
	/// You can omit parts of the type name from the displayed label by passing them in the attribute's constructor.
	///
	/// GitHub: https://github.com/NibbleByte/UnityWiseSerializeReference
	///
	/// </summary>
	internal class WiseSerializeReferenceDrawerAttribute : PropertyAttribute
	{
		/// <summary>
		/// If true, available types are shown in a classic context menu (GenericMenu)
		/// instead of the searchable dropdown window (like the "Add Component" one).
		/// </summary>
		public readonly bool UseGenericMenu;

		/// <summary>
		/// Remove these sub-strings from the displayed type name.
		/// </summary>
		public readonly string[] OmitFromTypeName;

		public WiseSerializeReferenceDrawerAttribute(params string[] omitFromTypeName)
		{
			UseGenericMenu = false;
			OmitFromTypeName = omitFromTypeName;
		}

		public WiseSerializeReferenceDrawerAttribute(bool useGenericMenu = false, params string[] omitFromTypeName)
		{
			UseGenericMenu = useGenericMenu;
			OmitFromTypeName = omitFromTypeName;
		}
	}


#if UNITY_EDITOR
	/// <summary>
	/// By default [SerializeReference] fields display empty data with no UI to populate it, so you can't do anything with it.
	/// Use this attribute next to [SerializeReference] to have a "+" button drawn next to the field.
	/// Pressing it will ask you to select the type to be instantiated - any class that inherits or implements the target field type.
	///
	/// If you want to customize the drawer, have your property drawer inherit this one and override one of the virtual methods,
	/// for example <see cref="GetPropertyHeight_Custom(SerializedProperty, GUIContent)"/> and <see cref="OnGUI_Custom(Rect, SerializedProperty, GUIContent, bool)"/>
	///
	/// If [SerializeReference] is not present default drawer is used.
	///
	/// Available types are shown in a searchable dropdown (like the "Add Component" one) or in a classic context menu.
	/// Override <see cref="UseGenericMenu"/> to choose which one (searchable dropdown by default).
	///
	/// To customize the displayed type name, override <see cref="FormatDisplayedTypeName(string)"/>.
	///
	/// ===== Example =====
	/// [CustomPropertyDrawer(typeof(MyClass))]
	/// public class MyClassDrawer : WiseSerializeReferenceBasePropertyDrawer
	/// {
	/// }
	///
	/// !!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!
	/// IMPORTANT: if you use [SerializeReference] with lists and you want to avoid duplicated references to the same instance,
	///			   use the <see cref="WiseSerializeReferenceValidation.ClearDuplicateReferences(UnityEngine.Object)"/> in your OnValidate() function!
	///	!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!
	///
	/// </summary>
#if UNITY_6000_7_OR_NEWER
	[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
	[CustomPropertyDrawer(typeof(WiseSerializeReferenceDrawerAttribute))]
	public class WiseSerializeReferenceBasePropertyDrawerCOPY : PropertyDrawer
	{
		protected const float s_ClearReferenceButtonWidth = 20f;

		protected static GUIStyle s_TypeLabelStyle;
		protected static GUIStyle s_BarButtonStyle;
		protected static GUIContent s_CreateContent;
		protected static GUIContent s_ClearContent;

		private double m_TypeLabelClickTime;
		private AdvancedDropdownState m_TypesDropdownState;

		/// <summary>
		/// If true, available types are shown in a classic context menu (<see cref="GenericMenu"/>)
		/// instead of the searchable dropdown window (like the "Add Component" one).
		/// Override to specify it in your inherited drawer.
		/// </summary>
		protected virtual bool UseGenericMenu => (attribute as WiseSerializeReferenceDrawerAttribute)?.UseGenericMenu ?? false;

		public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
		{
			if (property.propertyType == SerializedPropertyType.ManagedReference && string.IsNullOrEmpty(property.managedReferenceFullTypename)) {
				return EditorGUIUtility.singleLineHeight;
			} else {
				return GetPropertyHeight_Custom(property, label);
			}
		}

		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			if (s_TypeLabelStyle == null) {
				s_TypeLabelStyle = new GUIStyle(EditorStyles.miniBoldLabel) {
					wordWrap = false,
					alignment = TextAnchor.MiddleRight
				};

				s_BarButtonStyle = new GUIStyle(GUI.skin.button) {
					padding = new RectOffset(2, 2, 2, 2),
					fontStyle = FontStyle.Bold
				};

				s_CreateContent = new GUIContent(EditorGUIUtility.IconContent("CreateAddNew").image, "Create instance from list of available types");
				s_ClearContent = new GUIContent("X", "Remove instance"); //EditorGUIUtility.IconContent("CrossIcon");
			}

			// This property doesn't have the [SerializeReference] attribute.
			if (property.propertyType != SerializedPropertyType.ManagedReference) {
				OnGUI_Custom(position, property, label, false);
				return;
			}

			var buttonRect = position;
			buttonRect.x += buttonRect.width - s_ClearReferenceButtonWidth;
			buttonRect.width = s_ClearReferenceButtonWidth;
			buttonRect.height = EditorGUIUtility.singleLineHeight;

			bool isReferenceEmpty = string.IsNullOrEmpty(property.managedReferenceFullTypename);

			if (isReferenceEmpty) {
				label = EditorGUI.BeginProperty(position, label, property);

				EditorGUI.PrefixLabel(position, GUIUtility.GetControlID(FocusType.Passive), label);

				EditorGUI.EndProperty();

				if (QuickButton(buttonRect, Color.green, s_CreateContent)) {

					//List<Type> availableTypes = AppDomain.CurrentDomain.GetAssemblies()
					//	.SelectMany(assembly => assembly.GetTypes())
					//	.Where(type => type.IsClass && !type.IsAbstract && !type.IsValueType)
					//	//.Where(type => type.GetCustomAttribute<SerializableAttribute>(true) != null)	// TODO: Doesn't find parent attributes.
					//	.Where(type => typeof(T).IsAssignableFrom(type))
					//	.Where(type => type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) != null)
					//	.ToList()
					//	;

					string[] fieldTypeNameParts = property.managedReferenceFieldTypename.Split(' ');
					string assemblyShortName = fieldTypeNameParts[0] + ",";
					string typeName = fieldTypeNameParts[1];

					// Assembly.FullName returns the full assembly name in this format:
					//		"DevLocker.Audio, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null"
					// but Unity managedReferenceFieldTypename provides the simple assembly name and type in this format (notice the space):
					//		"DevLocker.Audio DevLocker.Audio.AudioPlayerAsset/AudioConductor"
#if UNITY_6000_7_OR_NEWER
					var assembly = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies().First(a => a.FullName.StartsWith(assemblyShortName));
#else
					var assembly = AppDomain.CurrentDomain.GetAssemblies().First(a => a.FullName.StartsWith(assemblyShortName));
#endif
					Type fieldType = assembly.GetType(typeName, throwOnError: true);

					var availableTypes = TypeCache.GetTypesDerivedFrom(fieldType)
						.Where(t => !t.IsAbstract && !t.ContainsGenericParameters)
						.Select(t => KeyValuePair.Create(t, FormatDisplayedTypeNameSafe(t.Name)))
						.ToList();

					if (!fieldType.IsAbstract && !fieldType.ContainsGenericParameters) {
						availableTypes.Add(KeyValuePair.Create(fieldType, FormatDisplayedTypeNameSafe(fieldType.Name)));
					}

					availableTypes.Sort((a, b) => a.Value.CompareTo(b.Value));

					ShowTypesMenu(position, property, fieldType, availableTypes);
				}

			} else {
				OnGUI_Custom(position, property, label, true);
			}
		}

		/// <summary>
		/// Shows the menu with available types to instantiate. Which menu is used depends on <see cref="UseGenericMenu"/>.
		/// Override to show your own UI. Call <see cref="AssignNewInstance(SerializedObject, string, Type)"/> when a type is selected.
		/// </summary>
		protected virtual void ShowTypesMenu(Rect position, SerializedProperty property, Type fieldType, List<KeyValuePair<Type, string>> availableTypes)
		{
			// Menus invoke the callback later, outside of OnGUI, so don't hold on to the SerializedProperty itself.
			SerializedObject serializedObject = property.serializedObject;
			string propertyPath = property.propertyPath;

			if (UseGenericMenu) {
				var menu = new GenericMenu();
				foreach (var pair in availableTypes) {
					menu.AddItem(new GUIContent(pair.Value), false, () => AssignNewInstance(serializedObject, propertyPath, pair.Key));
				}

				menu.ShowAsContext();

			} else {
				// Open under the value part of the field (after the label).
				var dropdownRect = position;
				dropdownRect.xMin += EditorGUIUtility.labelWidth;
				dropdownRect.height = EditorGUIUtility.singleLineHeight;

				m_TypesDropdownState ??= new AdvancedDropdownState();

				var dropdown = new WiseSerializeReferenceTypesDropdown(m_TypesDropdownState, fieldType.Name, availableTypes,
					type => AssignNewInstance(serializedObject, propertyPath, type));

				dropdown.Show(dropdownRect);
			}
		}

		/// <summary>
		/// Creates new instance of the given type and assigns it to the managed reference property.
		/// </summary>
		protected static void AssignNewInstance(SerializedObject serializedObject, string propertyPath, Type type)
		{
			serializedObject.Update();

			SerializedProperty property = serializedObject.FindProperty(propertyPath);
			if (property == null)
				return;

			property.managedReferenceValue = Activator.CreateInstance(type);
			serializedObject.ApplyModifiedProperties();
		}

		/// <summary>
		/// Override this to change the height of the displayed data.
		/// </summary>
		protected virtual float GetPropertyHeight_Custom(SerializedProperty property, GUIContent label)
		{
			return EditorGUI.GetPropertyHeight(property);
		}

		/// <summary>
		/// Override to customize how data is displayed.
		/// NOTE: To have a clear button, make sure you call <see cref="DrawClearButton(SerializedProperty, Rect, Color, string)"/>!
		/// </summary>
		protected virtual void OnGUI_Custom(Rect position, SerializedProperty property, GUIContent label, bool isManagedReference)
		{
			if (isManagedReference) {
				var barRect = position;
				barRect.height = EditorGUIUtility.singleLineHeight;

				OnGUI_CustomReferenceBar(barRect, property);
			}

			OnGUI_CustomData(position, property, label);
		}

		/// <summary>
		/// Override this to change how the header bar with reference controls looks like.
		/// NOTE: To have a clear button, make sure you call <see cref="DrawClearButton(SerializedProperty, Rect, Color, string)"/>!
		/// </summary>
		protected virtual void OnGUI_CustomReferenceBar(Rect barRect, SerializedProperty property)
		{
			var clearButtonRect = barRect;
			clearButtonRect.x += clearButtonRect.width - s_ClearReferenceButtonWidth;
			clearButtonRect.width = s_ClearReferenceButtonWidth;

			var typeLabelRect = barRect;
			typeLabelRect.width -= s_ClearReferenceButtonWidth + 2 /* padding */;

			DrawManagedTypeLabel(typeLabelRect, property, Color.white * 0.8f);

			DrawClearButton(clearButtonRect, property, Color.red, s_ClearContent);
		}

		/// <summary>
		/// Override this to change how the referenced object looks like.
		/// </summary>
		protected virtual void OnGUI_CustomData(Rect position, SerializedProperty property, GUIContent label)
		{
			//label = EditorGUI.BeginProperty(position, label, property);
			//EditorGUI.PrefixLabel(position, GUIUtility.GetControlID(FocusType.Passive), label);

			EditorGUI.PropertyField(position, property, label, true);

			//EditorGUI.EndProperty();
		}

		/// <summary>
		/// Override to format the displayed type name yourself.
		/// </summary>
		protected virtual string FormatDisplayedTypeName(string typeName)
		{
			string[] omitFromTypeName = (attribute as WiseSerializeReferenceDrawerAttribute)?.OmitFromTypeName ?? Array.Empty<string>();

			string displayTypeName = typeName;
			foreach (string omitSubstring in omitFromTypeName) {
				if (string.IsNullOrWhiteSpace(omitSubstring))
					continue;

				displayTypeName = displayTypeName.Replace(omitSubstring, "");
			}

			return ObjectNames.NicifyVariableName(displayTypeName);
		}

		private string FormatDisplayedTypeNameSafe(string typeName)
		{
			string result = FormatDisplayedTypeName(typeName);
			return string.IsNullOrWhiteSpace(result) ? typeName : result;
		}

		/// <summary>
		/// Draw label with the name of the managed type.
		/// Use <see cref="FormatDisplayedTypeName(string)"/> to customize the displayed name.
		/// </summary>
		protected void DrawManagedTypeLabel(Rect typeLabelRect, SerializedProperty property, Color color, GUIStyle style = null)
		{
			if (style == null) {
				style = s_TypeLabelStyle;
			}

			// managedReferenceFullTypename provides the simple assembly name and type in this format (notice the space):
			// "DevLocker.Audio DevLocker.Audio.AudioPlayerAsset/AudioConductor"

			// If missing, start index is 0, so it's ok.
			int assemblyIndex = property.managedReferenceFullTypename.IndexOf(" ") + 1;

			int typeIndex = property.managedReferenceFullTypename.LastIndexOf(".");
			if (typeIndex == -1) {
				// In case there is no namespace, just start after the assembly.
				typeIndex = assemblyIndex;
			} else {
				typeIndex++; // Start should be after the dot.
			}

			string typeName = property.managedReferenceFullTypename.Substring(typeIndex);
			string displayTypeName = FormatDisplayedTypeNameSafe(typeName);

			GUIContent displayTypeNameContent = new GUIContent(displayTypeName);
			displayTypeNameContent.tooltip = $"Full managed type name:\n{property.managedReferenceFullTypename.Substring(assemblyIndex)}";

			Vector2 labelSize = style.CalcSize(displayTypeNameContent);
			typeLabelRect.x += typeLabelRect.width - labelSize.x;
			typeLabelRect.width = labelSize.x;

			var prevColor = GUI.color;
			GUI.color = color;


			if (GUI.Button(typeLabelRect, displayTypeNameContent, style)) {
				MonoScript asset = AssetDatabase.FindAssets($"t:script {typeName}")
							.Select(AssetDatabase.GUIDToAssetPath)
							.Select(AssetDatabase.LoadAssetAtPath<MonoScript>)
							.FirstOrDefault();

				if (asset) {
					// Detect double-click as Event.current.clickCount is weird.
					if (EditorApplication.timeSinceStartup - m_TypeLabelClickTime < 0.3) {
						AssetDatabase.OpenAsset(asset);
					} else {
						EditorGUIUtility.PingObject(asset);
					}

					m_TypeLabelClickTime = EditorApplication.timeSinceStartup;
					GUIUtility.ExitGUI();

				} else {
					EditorGUIUtility.systemCopyBuffer = typeName;
					EditorWindow.focusedWindow?.ShowNotification(new GUIContent("Copied!"));
				}
			}
			EditorGUIUtility.AddCursorRect(typeLabelRect, MouseCursor.Link);

			GUI.color = prevColor;
		}

		/// <summary>
		/// Draw the "Clear" button the way you want.
		/// NOTE: if button is pressed, <see cref="GUIUtility.ExitGUI"/> is called, preventing the code from resuming with empty reference.
		/// </summary>
		protected void DrawClearButton(Rect buttonRect, SerializedProperty property, Color color, GUIContent content)
		{
			if (QuickButton(buttonRect, color, content)) {
				property.managedReferenceValue = null;
				property.serializedObject.ApplyModifiedProperties();
				GUIUtility.ExitGUI();
			}
		}

		private bool QuickButton(Rect buttonRect, Color color, GUIContent content)
		{
			var prevBackground = GUI.backgroundColor;
			bool clicked = false;

			GUI.backgroundColor = color;
			if (GUI.Button(buttonRect, content, s_BarButtonStyle)) {
				clicked = true;
			}

			GUI.backgroundColor = prevBackground;

			return clicked;
		}
	}

	/// <summary>
	/// Searchable dropdown (like the "Add Component" one) listing the types available for instantiation.
	/// </summary>
	public class WiseSerializeReferenceTypesDropdown : AdvancedDropdown
	{
		private class TypeItem : AdvancedDropdownItem
		{
			public readonly Type Type;

			public TypeItem(string name, Type type) : base(name)
			{
				Type = type;
			}
		}

		private readonly string m_Title;
		private readonly IReadOnlyList<KeyValuePair<Type, string>> m_Types;
		private readonly Action<Type> m_OnTypeSelected;

		public WiseSerializeReferenceTypesDropdown(AdvancedDropdownState state, string title, IReadOnlyList<KeyValuePair<Type, string>> types, Action<Type> onTypeSelected)
			: base(state)
		{
			m_Title = title;
			m_Types = types;
			m_OnTypeSelected = onTypeSelected;

			minimumSize = new Vector2(220f, 0f);
		}

		protected override AdvancedDropdownItem BuildRoot()
		{
			var root = new AdvancedDropdownItem(m_Title);

			// Types with the same formatted name (different namespaces) get their namespace and full type name displayed to tell them apart.
			var duplicateNames = new HashSet<string>(m_Types.GroupBy(pair => pair.Value).Where(g => g.Count() > 1).Select(g => g.Key));

			foreach (var pair in m_Types) {
				string name = duplicateNames.Contains(pair.Value) && !string.IsNullOrEmpty(pair.Key.Namespace)
					? $"{pair.Key.Name} ({pair.Key.Namespace})"
					: pair.Value;

				root.AddChild(new TypeItem(name, pair.Key));
			}

			return root;
		}

		protected override void ItemSelected(AdvancedDropdownItem item)
		{
			if (item is TypeItem typeItem) {
				m_OnTypeSelected?.Invoke(typeItem.Type);
			}
		}
	}

#endif

	/// <summary>
	/// When you use [SerializeReference] on a list, if user adds elements via "Duplicate Array Element" context menu, the result will be duplicating the reference, not the instance.
	/// This tool will properly duplicate all serialized references inside a unity object.
	/// Just call it in your OnValidate() method.
	///
	/// https://discussions.unity.com/t/duplicating-a-serializereference-property/250097/3
	/// By Moe_Baker
	/// </summary>
	public static class WiseSerializeReferenceValidation
	{
		/// <summary>
		/// Call this in your OnValidate() method to ensure no [SerializeReference] references are duplicated.
		/// </summary>
		public static void ClearDuplicateReferences(UnityEngine.Object target)
		{
#if UNITY_EDITOR
			var managedObject = new SerializedObject(target);

			var iterator = managedObject.GetIterator();

			while (iterator.NextVisible(true)) {
				if (iterator.propertyType is not SerializedPropertyType.ManagedReference)
					continue;

				if (string.IsNullOrEmpty(iterator.managedReferenceFullTypename) || iterator.managedReferenceValue == null)
					continue;

				if (s_References.Add(iterator.managedReferenceValue))
					continue;

				iterator.managedReferenceValue = DuplicateReference(iterator.managedReferenceValue);
			}

			s_References.Clear();

			managedObject.ApplyModifiedProperties();
#endif
		}

#if UNITY_EDITOR
		private static object DuplicateReference(object original)
		{
			// Yeah, not the most optimal solution, but not many options that Unity allows us

			var type = original.GetType();

			// Json serialization uses the same serialization engine that the inspector uses
			// In other words, we will get all the values we are expecting
			var json = JsonUtility.ToJson(original);

			var clone = JsonUtility.FromJson(json, type);

			return clone;
		}

#if UNITY_6000_7_OR_NEWER
		[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
		private static HashSet<object> s_References = new(200, ReferenceEqualityComparer.Default);

#if UNITY_6000_7_OR_NEWER
		[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
		private class ReferenceEqualityComparer : IEqualityComparer<object>
		{
			// Ensure we always do a reference check
			public new bool Equals(object x, object y) => ReferenceEquals(x, y);

			// Default hashcode implementation of the type is good enough
			// I wanted to use the CLRs' internal hashcode mechanism, but I couldn't find a public API for it
			public int GetHashCode(object obj) => obj.GetHashCode();

			public static ReferenceEqualityComparer Default { get; } = new ReferenceEqualityComparer();
		}
#endif

	}

}
