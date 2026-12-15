using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 空中再発動用の身体・触手を共通カタログと既存のメッシュ切り替え設定へ登録します。
/// </summary>
public static class PlayerAirAnimationSetup
{
	[MenuItem("Tools/Animation/Setup Player Air Animations")]
	public static void Run()
	{
		try
		{
			Configure();
			Debug.Log("AIR_ANIMATION_SETUP_PASSED: 身体・触手のAir Aim/Standby/Jumpを登録しました。");
			System.IO.Directory.CreateDirectory("Logs");
			System.IO.File.WriteAllText("Logs/CodexAirAnimationSetupResult.txt", "PASSED");
		}
		catch (Exception exception)
		{
			Debug.LogException(exception);
			System.IO.Directory.CreateDirectory("Logs");
			System.IO.File.WriteAllText("Logs/CodexAirAnimationSetupResult.txt", exception.ToString());
			if (Application.isBatchMode) EditorApplication.Exit(1);
		}
	}

	internal static void Configure()
	{
		PlayerAnimationCatalog catalog = AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
		TentacleMeshSettings meshSettings = AssetDatabase.LoadAssetAtPath<TentacleMeshSettings>("Assets/Animation/TentacleMeshSettings.asset");
		if (catalog == null || meshSettings == null) throw new InvalidOperationException("共通カタログまたは触手メッシュ設定が見つかりません。");
		AnimatorController bodyController = catalog.BodyController as AnimatorController;
		AnimatorController tentacleController = catalog.TentacleController as AnimatorController;
		if (bodyController == null || tentacleController == null) throw new InvalidOperationException("身体・触手のAnimatorが未設定です。");

		string[] suffixes = { "Aim", "Standby", "Jump" };
		EPlayerAnimation[] animations = { EPlayerAnimation.SpecialMoveAirAim, EPlayerAnimation.SpecialMoveAirStandby, EPlayerAnimation.SpecialMoveAirJump };
		EPlayerAnimation[] originals = { EPlayerAnimation.SpecialMoveAim, EPlayerAnimation.SpecialMoveStandby, EPlayerAnimation.SpecialMoveJump };
		AnimationClip[] bodyClips = new AnimationClip[suffixes.Length];
		AnimationClip[] tentacleClips = new AnimationClip[suffixes.Length];
		AnimationClip[] ballBodyClips = new AnimationClip[suffixes.Length];
		AnimationClip[] ballTentacleClips = new AnimationClip[suffixes.Length];
		(Mesh Mesh, Bounds Bounds)[] meshes = new (Mesh, Bounds)[suffixes.Length];
		(Mesh Mesh, Bounds Bounds)[] ballMeshes = new (Mesh, Bounds)[suffixes.Length];
		// 素材参照がすべて有効であることを確認してから、既存アセットの登録を変更します。
		for (int index = 0; index < suffixes.Length; index++)
		{
			string bodyPath = $"Assets/Models/Player/SpecilMove_Air_{suffixes[index]}.fbx";
			string tentaclePath = $"Assets/Models/Tentacle/SpecilMove_Tentacl_Air_{suffixes[index]}.fbx";
			bodyClips[index] = LoadClip(bodyPath);
			tentacleClips[index] = LoadClip(tentaclePath);
			meshes[index] = LoadMesh(tentaclePath);
			string ballTentaclePath = $"Assets/Models/Tentacle/SpecilMove_Ball_Tentacl_Air_{suffixes[index]}.fbx";
			ballBodyClips[index] = LoadClip($"Assets/Models/Player/SpecilMove_Ball_Air_{suffixes[index]}.fbx");
			ballTentacleClips[index] = LoadClip(ballTentaclePath);
			ballMeshes[index] = LoadMesh(ballTentaclePath);
			if (catalog.Get(originals[index]) == null) throw new InvalidOperationException("差し替え元の通常動作が未登録です。");
		}

		SerializedObject serializedCatalog = new SerializedObject(catalog);
		SerializedObject serializedMeshes = new SerializedObject(meshSettings);
		for (int index = 0; index < animations.Length; index++)
		{
			string stateName = animations[index].ToString();
			string ballStateName = "SpecialMoveBallAir" + suffixes[index];
			string statePath = EnsureState(bodyController, "Base Layer", stateName);
			string ballStatePath = EnsureState(bodyController, "Base Layer", ballStateName);
			EnsureState(tentacleController, "Base Layer", stateName);
			EnsureState(tentacleController, "Base Layer", ballStateName);
			SerializedProperty definition = FindDefinition(serializedCatalog, animations[index]);
			SetBinding(definition, "m_Body", statePath, bodyClips[index]);
			SetBinding(definition, "m_Tentacle", statePath, tentacleClips[index]);
			PlayerAnimationDefinition original = catalog.Get(originals[index]);
			SetBinding(definition, "m_BallBody", ballStatePath, ballBodyClips[index]);
			SetBinding(definition, "m_BallTentacle", ballStatePath, ballTentacleClips[index]);
			definition.FindPropertyRelative("m_Loop").boolValue = animations[index] == EPlayerAnimation.SpecialMoveAirStandby;
			definition.FindPropertyRelative("m_BlendDuration").floatValue = original.BlendDuration;
			definition.FindPropertyRelative("m_Completion").intValue = (int)(index == 1 ? EPlayerAnimationCompletion.Hold : EPlayerAnimationCompletion.Next);
			definition.FindPropertyRelative("m_NextAnimation").intValue = (int)(index == 0 ? EPlayerAnimation.SpecialMoveAirStandby : index == 2 ? EPlayerAnimation.SpecialMoveFall : EPlayerAnimation.None);
			// Air JumpはFBXの80Fから始まるため、100Fに対応する通知はクリップ内の20Fです。
			definition.FindPropertyRelative("m_NotifyFrame").intValue = animations[index] == EPlayerAnimation.SpecialMoveAirJump ? 20 : original.NotifyFrame;

			SetMesh(serializedMeshes, statePath, meshes[index].Mesh, meshes[index].Bounds, visibilityClip: tentacleClips[index]);
			SetMesh(serializedMeshes, ballStatePath, ballMeshes[index].Mesh, ballMeshes[index].Bounds, visibilityClip: ballTentacleClips[index]);
		}
		serializedCatalog.ApplyModifiedPropertiesWithoutUndo();
		serializedMeshes.ApplyModifiedPropertiesWithoutUndo();
		AssetDatabase.SaveAssetIfDirty(catalog);
		AssetDatabase.SaveAssetIfDirty(meshSettings);
		PlayerAnimationCatalogSynchronizer.Synchronize(catalog);
	}

	internal static AnimationClip LoadClip(string path)
	{
		return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Single(clip => !clip.name.StartsWith("__preview__", StringComparison.Ordinal));
	}

	internal static (Mesh Mesh, Bounds Bounds) LoadMesh(string path)
	{
		Mesh mesh = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().Single();
		GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
		SkinnedMeshRenderer renderer = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(item => item.sharedMesh == mesh);
		return (mesh, renderer != null ? renderer.localBounds : mesh.bounds);
	}

	internal static SerializedProperty FindDefinition(SerializedObject catalog, EPlayerAnimation animation)
	{
		SerializedProperty definition = FindOrAppend(catalog.FindProperty("m_Animations"), "m_Animation", (int)animation, null);
		definition.FindPropertyRelative("m_Animation").intValue = (int)animation;
		return definition;
	}

	internal static void SetMesh(SerializedObject settings, string statePath, Mesh mesh, Bounds bounds, bool normalize = false,
		AnimationClip visibilityClip = null)
	{
		SerializedProperty entry = FindOrAppend(settings.FindProperty("m_Entries"), "m_StatePath", 0, statePath);
		entry.FindPropertyRelative("m_StatePath").stringValue = statePath;
		entry.FindPropertyRelative("m_Mesh").objectReferenceValue = mesh;
		entry.FindPropertyRelative("m_LocalBounds").boundsValue = bounds;
		entry.FindPropertyRelative("m_NormalizeBlendShapeWeights").boolValue = normalize;
		AnimationCurve visibility = null;
		if (visibilityClip != null)
		{
			foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(visibilityClip))
			{
				if (binding.path != "Rig:Character_Model/Rig:Tentacl" || binding.propertyName != "m_Enabled" ||
					!typeof(Renderer).IsAssignableFrom(binding.type)) continue;
				visibility = AnimationUtility.GetEditorCurve(visibilityClip, binding);
				break;
			}
		}
		entry.FindPropertyRelative("m_Visibility").animationCurveValue = visibility ?? new AnimationCurve();
		entry.FindPropertyRelative("m_VisibilityClipLength").floatValue = visibility != null ? visibilityClip.length : 0f;
	}

	internal static void SetBinding(SerializedProperty definition, string prefix, string state, AnimationClip clip)
	{
		definition.FindPropertyRelative(prefix + "State").stringValue = state;
		definition.FindPropertyRelative(prefix + "Clip").objectReferenceValue = clip;
	}

	private static SerializedProperty FindOrAppend(SerializedProperty array, string property, int animation, string path)
	{
		for (int index = 0; index < array.arraySize; index++)
		{
			SerializedProperty item = array.GetArrayElementAtIndex(index);
			SerializedProperty key = item.FindPropertyRelative(property);
			if (path != null ? key.stringValue == path : key.intValue == animation) return item;
		}
		int next = array.arraySize;
		array.InsertArrayElementAtIndex(next);
		return array.GetArrayElementAtIndex(next);
	}

	internal static string EnsureState(AnimatorController controller, string layer, string name)
	{
		AnimatorStateMachine machine = controller.layers.Single(item => item.name == layer).stateMachine;
		if (!machine.states.Any(child => child.state.name == name))
		{
			machine.AddState(name);
			EditorUtility.SetDirty(machine);
			EditorUtility.SetDirty(controller);
		}
		return layer + "." + name;
	}
}
