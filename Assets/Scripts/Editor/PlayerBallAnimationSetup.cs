using System;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 所持中の方向待機と空中取得の素材を既存の再生レイヤーへ登録します。
/// </summary>
public static class PlayerBallAnimationSetup
{
	[MenuItem("Tools/Animation/Setup Player Ball Animations")]
	public static void Run()
	{
		Directory.CreateDirectory("Logs");
		try
		{
			PlayerAnimationCatalog catalog = AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
			TentacleMeshSettings meshes = AssetDatabase.LoadAssetAtPath<TentacleMeshSettings>("Assets/Animation/TentacleMeshSettings.asset");
			ConfigureAcquisition(catalog, meshes);
			ConfigureBodyAimBlend(catalog);
			PlayerAirAnimationSetup.Configure();
			TentacleAimBlendSetup.Configure(true);
			File.WriteAllText("Logs/PlayerBallAnimationSetup.txt", "PASSED");
			Debug.Log("所持中の方向待機・空中再発動、空中CatchとUltra Getを登録しました。");
		}
		catch (Exception exception)
		{
			File.WriteAllText("Logs/PlayerBallAnimationSetup.txt", exception.ToString());
			Debug.LogException(exception);
			if (Application.isBatchMode) EditorApplication.Exit(1);
		}
	}

	private static void ConfigureBodyAimBlend(PlayerAnimationCatalog catalog)
	{
		const string prefix = "Assets/Models/Player/SpecilMove_Ball_";
		PlayerAimBlendSettings settings = TentacleAimBlendSetup.SaveSettings("PlayerBallAimBlendSettings", catalog.AimBlendSettings.InputBlendDuration,
			PlayerAirAnimationSetup.LoadClip(prefix + "Forward_Standby.fbx"),
			PlayerAirAnimationSetup.LoadClip(prefix + "Successor_Standby.fbx"),
			PlayerAirAnimationSetup.LoadClip(prefix + "Left_Standby.fbx"),
			PlayerAirAnimationSetup.LoadClip(prefix + "Right_Standby.fbx"));
		SerializedObject serialized = new SerializedObject(catalog);
		serialized.FindProperty("m_BallAimBlendSettings").objectReferenceValue = settings;
		serialized.ApplyModifiedPropertiesWithoutUndo();
		AssetDatabase.SaveAssetIfDirty(catalog);
	}

	private static void ConfigureAcquisition(PlayerAnimationCatalog catalog, TentacleMeshSettings meshes)
	{
		SerializedObject serializedCatalog = new SerializedObject(catalog);
		SerializedObject serializedMeshes = new SerializedObject(meshes);
		EBallAcquisitionPhase[] phases = { EBallAcquisitionPhase.Catch, EBallAcquisitionPhase.Set, EBallAcquisitionPhase.Charge,
			EBallAcquisitionPhase.Lock, EBallAcquisitionPhase.Aim, EBallAcquisitionPhase.Shot, EBallAcquisitionPhase.Running, EBallAcquisitionPhase.Contain };
		foreach (EBallAcquisitionPhase phase in phases)
		{
			bool catchOnly = phase == EBallAcquisitionPhase.Catch;
			string stateName = catchOnly ? "Catch_Air" : $"Ultra_Get_Air_{phase}";
			AnimationClip bodyClip = PlayerAirAnimationSetup.LoadClip($"Assets/Models/Player/{stateName}.fbx");
			string bodyState = PlayerAirAnimationSetup.EnsureState((AnimatorController)catalog.BodyController, "Catch Layer", stateName);
			SerializedProperty definition = PlayerAirAnimationSetup.FindDefinition(serializedCatalog, PlayerAnimationCatalog.GetAcquisitionAnimation(phase, true));
			PlayerAirAnimationSetup.SetBinding(definition, "m_Body", bodyState, bodyClip);
			PlayerAirAnimationSetup.SetBinding(definition, "m_BallBody", "", null);
			PlayerAirAnimationSetup.SetBinding(definition, "m_BallTentacle", "", null);
			if (catchOnly) PlayerAirAnimationSetup.SetBinding(definition, "m_Tentacle", "", null);
			else
			{
				string path = $"Assets/Models/Tentacle/Ultra_Get_Tentacl_Air_{phase}.fbx";
				string state = PlayerAirAnimationSetup.EnsureState((AnimatorController)catalog.TentacleController, "Catch Layer", stateName);
				(Mesh mesh, Bounds bounds) = PlayerAirAnimationSetup.LoadMesh(path);
				AnimationClip clip = PlayerAirAnimationSetup.LoadClip(path);
				PlayerAirAnimationSetup.SetBinding(definition, "m_Tentacle", state, clip);
				PlayerAirAnimationSetup.SetMesh(serializedMeshes, state, mesh, bounds, visibilityClip: clip);
			}

			PlayerAnimationDefinition ground = catalog.Get(PlayerAnimationCatalog.GetAcquisitionAnimation(phase));
			EBallAcquisitionPhase nextPhase = PlayerAnimationCatalog.GetAcquisitionPhase(ground.NextAnimation);
			definition.FindPropertyRelative("m_Loop").boolValue = ground.Loop;
			definition.FindPropertyRelative("m_BlendDuration").floatValue = ground.BlendDuration;
			definition.FindPropertyRelative("m_Completion").intValue = (int)ground.Completion;
			definition.FindPropertyRelative("m_NextAnimation").intValue = (int)PlayerAnimationCatalog.GetAcquisitionAnimation(nextPhase, true);
			definition.FindPropertyRelative("m_NotifyFrame").intValue = ground.NotifyFrame;
		}

		serializedCatalog.ApplyModifiedPropertiesWithoutUndo();
		serializedMeshes.ApplyModifiedPropertiesWithoutUndo();
		AssetDatabase.SaveAssetIfDirty(catalog);
		AssetDatabase.SaveAssetIfDirty(meshes);
	}
}
