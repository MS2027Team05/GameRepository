using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 地上のボール奪いに前後左右の差分を登録し、触手を共通メッシュへベイクします。
/// </summary>
public static class PlayerAcquisitionBlendSetup
{
	[MenuItem("Tools/Animation/Build Player Acquisition Blend")]
	public static void Run()
	{
		var catalog = AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
		var meshes = AssetDatabase.LoadAssetAtPath<TentacleMeshSettings>("Assets/Animation/TentacleMeshSettings.asset");
		var serializedCatalog = new SerializedObject(catalog);
		var serializedMeshes = new SerializedObject(meshes);
		EBallAcquisitionPhase[] phases =
		{
			EBallAcquisitionPhase.Set, EBallAcquisitionPhase.Charge, EBallAcquisitionPhase.Aim, EBallAcquisitionPhase.Running
		};
		var replacements = new List<(TentacleAimBlendMeshAsset Container, Mesh Mesh)>(phases.Length);
		try
		{
			foreach (EBallAcquisitionPhase phase in phases)
				ConfigurePhase(catalog, serializedCatalog, serializedMeshes, phase, replacements);
		}
		catch
		{
			foreach (var (container, mesh) in replacements) RemoveGeneratedMesh(container, mesh);
			throw;
		}

		serializedCatalog.ApplyModifiedPropertiesWithoutUndo();
		serializedMeshes.ApplyModifiedPropertiesWithoutUndo();
		PlayerAnimationCatalogSynchronizer.Synchronize(catalog);
		AssetDatabase.SaveAssetIfDirty(catalog);
		AssetDatabase.SaveAssetIfDirty(meshes);

		// 再生設定に新しい参照を保存してから、前回生成したメッシュを外します。
		foreach (var (container, mesh) in replacements)
		{
			Mesh previous = container.Mesh;
			var serialized = new SerializedObject(container);
			serialized.FindProperty("m_Mesh").objectReferenceValue = mesh;
			serialized.ApplyModifiedPropertiesWithoutUndo();
			AssetDatabase.SaveAssetIfDirty(container);
			if (previous != null) RemoveGeneratedMesh(container, previous);
		}

		Debug.Log("地上のボール奪いに身体と触手の前後左右の差分を登録しました。");
	}

	private static void ConfigurePhase(PlayerAnimationCatalog catalog, SerializedObject serializedCatalog,
		SerializedObject serializedMeshes, EBallAcquisitionPhase phase, List<(TentacleAimBlendMeshAsset Container, Mesh Mesh)> replacements)
	{
		const string body = "Assets/Models/Player/Ultra_Get_";
		const string tentacle = "Assets/Models/Tentacle/Ultra_Get_Tentacl_";
		string centerPath = $"Assets/Models/Tentacle/Ultra_Get_Tetacl_{phase}.fbx";
		AnimationClip sourceCenter = PlayerAirAnimationSetup.LoadClip(centerPath);
		AnimationClip bodyForward = PlayerAirAnimationSetup.LoadClip($"{body}Forward_{phase}.fbx");
		AnimationClip bodyBackward = PlayerAirAnimationSetup.LoadClip($"{body}Successor_{phase}.fbx");
		AnimationClip bodyLeft = PlayerAirAnimationSetup.LoadClip($"{body}Left_{phase}.fbx");
		AnimationClip bodyRight = PlayerAirAnimationSetup.LoadClip($"{body}Right_{phase}.fbx");
		EPlayerAnimation animation = PlayerAnimationCatalog.GetAcquisitionAnimation(phase);
		PlayerAnimationDefinition definition = catalog.Get(animation);
		if (definition == null || definition.Duration <= 0f ||
			bodyForward.length <= 0f || bodyBackward.length <= 0f || bodyLeft.length <= 0f || bodyRight.length <= 0f)
			throw new InvalidOperationException($"方向ブレンド用の身体クリップを取得できません: {phase}");

		string stem = $"TentacleAcquisition{phase}Blend";
		string[] paths =
		{
			centerPath, $"{tentacle}Forward_{phase}.fbx", $"{tentacle}Successor_{phase}.fbx",
			$"{tentacle}Left_{phase}.fbx", $"{tentacle}Right_{phase}.fbx"
		};
		string[] directions = { "Center", "Forward", "Backward", "Left", "Right" };
		// 同じ面でも素材ごとに結合される頂点が異なるため、全方向に必要な頂点を残します。
		TentacleAimBlendBaker.Result result = TentacleAimBlendBaker.Bake(paths, stem, definition.Loop, splitWeldedVertices: true);
		try
		{
			for (int index = 0; index < result.Clips.Length; index++)
				result.Clips[index] = TentacleAimBlendSetup.Save(result.Clips[index],
					$"{TentacleAimBlendSetup.OutputFolder}/{stem}{directions[index]}.anim");

			// GPUの変形データが旧メッシュのまま残るため、生成したMeshを別のサブアセットとして追加します。
			TentacleAimBlendMeshAsset container = TentacleAimBlendSetup.GetOrCreateMeshContainer(stem);
			AssetDatabase.AddObjectToAsset(result.Mesh, container);
			replacements.Add((container, result.Mesh));
			EditorUtility.SetDirty(container);
			AssetDatabase.SaveAssetIfDirty(container);

			SerializedProperty entry = PlayerAirAnimationSetup.FindDefinition(serializedCatalog, animation);
			entry.FindPropertyRelative("m_AcquisitionBodyForward").objectReferenceValue = bodyForward;
			entry.FindPropertyRelative("m_AcquisitionBodyBackward").objectReferenceValue = bodyBackward;
			entry.FindPropertyRelative("m_AcquisitionBodyLeft").objectReferenceValue = bodyLeft;
			entry.FindPropertyRelative("m_AcquisitionBodyRight").objectReferenceValue = bodyRight;
			entry.FindPropertyRelative("m_TentacleClip").objectReferenceValue = result.Clips[0];
			entry.FindPropertyRelative("m_AcquisitionTentacleForward").objectReferenceValue = result.Clips[1];
			entry.FindPropertyRelative("m_AcquisitionTentacleBackward").objectReferenceValue = result.Clips[2];
			entry.FindPropertyRelative("m_AcquisitionTentacleLeft").objectReferenceValue = result.Clips[3];
			entry.FindPropertyRelative("m_AcquisitionTentacleRight").objectReferenceValue = result.Clips[4];
			PlayerAirAnimationSetup.SetMesh(serializedMeshes, definition.TentacleState, result.Mesh, result.Bounds, true, sourceCenter);
		}
		finally { TentacleAimBlendBaker.Destroy(result); }
	}

	private static void RemoveGeneratedMesh(TentacleAimBlendMeshAsset container, Mesh mesh)
	{
		AssetDatabase.RemoveObjectFromAsset(mesh);
		UnityEngine.Object.DestroyImmediate(mesh);
		EditorUtility.SetDirty(container);
		AssetDatabase.SaveAssetIfDirty(container);
	}
}
