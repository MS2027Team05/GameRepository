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

	private static void Configure()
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
		Mesh[] meshes = new Mesh[suffixes.Length];
		Bounds[] bounds = new Bounds[suffixes.Length];
		// 素材参照がすべて有効であることを確認してから、既存アセットの登録を変更します。
		for (int index = 0; index < suffixes.Length; index++)
		{
			string bodyPath = $"Assets/Models/Player/SpecilMove_Air_{suffixes[index]}.fbx";
			string tentaclePath = $"Assets/Models/Tentacle/SpecilMove_Tentacl_Air_{suffixes[index]}.fbx";
			bodyClips[index] = LoadClip(bodyPath);
			tentacleClips[index] = LoadClip(tentaclePath);
			meshes[index] = AssetDatabase.LoadAllAssetsAtPath(tentaclePath).OfType<Mesh>().Single();
			GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(tentaclePath);
			SkinnedMeshRenderer renderer = model.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(item => item.sharedMesh == meshes[index]);
			bounds[index] = renderer != null ? renderer.localBounds : meshes[index].bounds;
			if (catalog.Get(originals[index]) == null) throw new InvalidOperationException("差し替え元の通常動作が未登録です。");
		}

		SerializedObject serializedCatalog = new SerializedObject(catalog);
		SerializedProperty definitions = serializedCatalog.FindProperty("m_Animations");
		SerializedObject serializedMeshes = new SerializedObject(meshSettings);
		SerializedProperty entries = serializedMeshes.FindProperty("m_Entries");
		for (int index = 0; index < animations.Length; index++)
		{
			string stateName = animations[index].ToString();
			string statePath = "Base Layer." + stateName;
			EnsureState(bodyController, stateName);
			EnsureState(tentacleController, stateName);
			SerializedProperty definition = FindOrAppend(definitions, "m_Animation", (int)animations[index], null);
			definition.FindPropertyRelative("m_Animation").intValue = (int)animations[index];
			SetBinding(definition, "m_Body", statePath, bodyClips[index]);
			SetBinding(definition, "m_Tentacle", statePath, tentacleClips[index]);
			// 途中で取得した場合も、所持専用モーションの参照を優先します。
			PlayerAnimationDefinition original = catalog.Get(originals[index]);
			SetBinding(definition, "m_BallBody", original.BallBodyState, original.BallBodyClip);
			SetBinding(definition, "m_BallTentacle", original.BallTentacleState, original.BallTentacleClip);
			definition.FindPropertyRelative("m_Loop").boolValue = animations[index] == EPlayerAnimation.SpecialMoveAirStandby;
			definition.FindPropertyRelative("m_BlendDuration").floatValue = original.BlendDuration;
			definition.FindPropertyRelative("m_Completion").intValue = (int)(index == 1 ? EPlayerAnimationCompletion.Hold : EPlayerAnimationCompletion.Next);
			definition.FindPropertyRelative("m_NextAnimation").intValue = (int)(index == 0 ? EPlayerAnimation.SpecialMoveAirStandby : index == 2 ? EPlayerAnimation.SpecialMoveFall : EPlayerAnimation.None);
			definition.FindPropertyRelative("m_NotifyFrame").intValue = original.NotifyFrame;

			SerializedProperty entry = FindOrAppend(entries, "m_StatePath", 0, statePath);
			entry.FindPropertyRelative("m_StatePath").stringValue = statePath;
			entry.FindPropertyRelative("m_Mesh").objectReferenceValue = meshes[index];
			entry.FindPropertyRelative("m_LocalBounds").boundsValue = bounds[index];
			entry.FindPropertyRelative("m_NormalizeBlendShapeWeights").boolValue = false;
		}
		serializedCatalog.ApplyModifiedPropertiesWithoutUndo();
		serializedMeshes.ApplyModifiedPropertiesWithoutUndo();
		AssetDatabase.SaveAssetIfDirty(catalog);
		AssetDatabase.SaveAssetIfDirty(meshSettings);
		PlayerAnimationCatalogSynchronizer.Synchronize(catalog);
	}

	private static AnimationClip LoadClip(string path)
	{
		return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().Single(clip => !clip.name.StartsWith("__preview__", StringComparison.Ordinal));
	}

	private static void SetBinding(SerializedProperty definition, string prefix, string state, AnimationClip clip)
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

	private static void EnsureState(AnimatorController controller, string name)
	{
		AnimatorStateMachine machine = controller.layers.Single(layer => layer.name == "Base Layer").stateMachine;
		if (machine.states.Any(child => child.state.name == name)) return;
		machine.AddState(name);
		EditorUtility.SetDirty(machine);
		EditorUtility.SetDirty(controller);
	}
}
