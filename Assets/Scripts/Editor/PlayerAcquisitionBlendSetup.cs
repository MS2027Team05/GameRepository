using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 地上のボール奪いに前後差分を登録し、触手を共通メッシュへベイクします。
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
		foreach (EBallAcquisitionPhase phase in phases)
			ConfigurePhase(catalog, serializedCatalog, serializedMeshes, phase);

		serializedCatalog.ApplyModifiedPropertiesWithoutUndo();
		serializedMeshes.ApplyModifiedPropertiesWithoutUndo();
		PlayerAnimationCatalogSynchronizer.Synchronize(catalog);
		AssetDatabase.SaveAssetIfDirty(catalog);
		AssetDatabase.SaveAssetIfDirty(meshes);
		Debug.Log("地上のボール奪いに身体と触手の前後差分を登録しました。");
	}

	private static void ConfigurePhase(PlayerAnimationCatalog catalog, SerializedObject serializedCatalog,
		SerializedObject serializedMeshes, EBallAcquisitionPhase phase)
	{
		const string body = "Assets/Models/Player/Ultra_Get_";
		const string tentacle = "Assets/Models/Tentacle/Ultra_Get_Tentacl_";
		string centerPath = $"Assets/Models/Tentacle/Ultra_Get_Tetacl_{phase}.fbx";
		AnimationClip sourceCenter = PlayerAirAnimationSetup.LoadClip(centerPath);
		AnimationClip bodyForward = PlayerAirAnimationSetup.LoadClip($"{body}Forward_{phase}.fbx");
		AnimationClip bodyBackward = PlayerAirAnimationSetup.LoadClip($"{body}Successor_{phase}.fbx");
		EPlayerAnimation animation = PlayerAnimationCatalog.GetAcquisitionAnimation(phase);
		PlayerAnimationDefinition definition = catalog.Get(animation);
		if (definition == null || definition.Duration <= 0f || bodyForward.length <= 0f || bodyBackward.length <= 0f)
			throw new InvalidOperationException($"方向ブレンド用の身体クリップを取得できません: {phase}");

		string stem = $"TentacleAcquisition{phase}Blend";
		string[] paths = { centerPath, $"{tentacle}Forward_{phase}.fbx", $"{tentacle}Successor_{phase}.fbx" };
		string[] directions = { "Center", "Forward", "Backward" };
		// 同じ面でも素材ごとに結合される頂点が異なるため、全方向に必要な頂点を残します。
		TentacleAimBlendBaker.Result result = TentacleAimBlendBaker.Bake(paths, stem, definition.Loop, splitWeldedVertices: true);
		try
		{
			result.Mesh = TentacleAimBlendSetup.SaveMesh(result.Mesh, stem);
			for (int index = 0; index < result.Clips.Length; index++)
				result.Clips[index] = TentacleAimBlendSetup.Save(result.Clips[index],
					$"{TentacleAimBlendSetup.OutputFolder}/{stem}{directions[index]}.anim");

			SerializedProperty entry = PlayerAirAnimationSetup.FindDefinition(serializedCatalog, animation);
			entry.FindPropertyRelative("m_AcquisitionBodyForward").objectReferenceValue = bodyForward;
			entry.FindPropertyRelative("m_AcquisitionBodyBackward").objectReferenceValue = bodyBackward;
			entry.FindPropertyRelative("m_TentacleClip").objectReferenceValue = result.Clips[0];
			entry.FindPropertyRelative("m_AcquisitionTentacleForward").objectReferenceValue = result.Clips[1];
			entry.FindPropertyRelative("m_AcquisitionTentacleBackward").objectReferenceValue = result.Clips[2];
			PlayerAirAnimationSetup.SetMesh(serializedMeshes, definition.TentacleState, result.Mesh, result.Bounds, true, sourceCenter);
		}
		finally { TentacleAimBlendBaker.Destroy(result); }
	}
}
