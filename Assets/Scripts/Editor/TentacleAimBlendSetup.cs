using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 共通化した派生アセットを、所持状態に対応する通常待機へ接続します。
/// </summary>
public static class TentacleAimBlendSetup
{
	public static string OutputFolder => "Assets/Animation/Generated";

	[MenuItem("Tools/Animation/Build Tentacle Aim Blend")]
	public static void Run()
	{
		try
		{
			Configure(false);
			// この処理が旧形式で生成した大きなテキストメッシュだけを片付けます。
			string legacyPath = OutputFolder + "/TentacleAimBlendMesh.asset";
			if (AssetDatabase.LoadMainAssetAtPath(legacyPath) is Mesh) AssetDatabase.DeleteAsset(legacyPath);
			WriteResult("PASSED");
			Debug.Log("TENTACLE_AIM_BLEND_PASSED: 共通メッシュと5動作の派生クリップを生成し、方向ブレンドを検証しました。");
		}
		catch (Exception exception)
		{
			WriteResult(exception.ToString()); Debug.LogException(exception);
		}
	}

	internal static void Configure(bool hasBall)
	{
		PlayerAnimationCatalog catalog = AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
		PlayerAimBlendSettings bodySettings = catalog != null ? catalog.GetAimBlendSettings(false, hasBall) : null;
		if (bodySettings == null) throw new InvalidOperationException("身体側の方向設定が見つかりません。");
		TentacleAimBlendBaker.Result result = TentacleAimBlendBaker.Bake(hasBall);
		try
		{
			if (!AssetDatabase.IsValidFolder(OutputFolder)) AssetDatabase.CreateFolder("Assets/Animation", "Generated");
			string prefix = hasBall ? "TentacleBallAimBlend" : "TentacleAimBlend";
			result.Mesh = SaveMesh(result.Mesh, prefix);
			for (int index = 0; index < result.Clips.Length; index++)
				result.Clips[index] = Save(result.Clips[index], $"{OutputFolder}/{prefix}_{index}.anim");
			PlayerAimBlendSettings settings = SaveSettings(prefix + "Settings", bodySettings.InputBlendDuration,
				result.Clips[1], result.Clips[2], result.Clips[3], result.Clips[4]);

			SerializedObject serializedCatalog = new SerializedObject(catalog);
			serializedCatalog.FindProperty(hasBall ? "m_BallTentacleAimBlendSettings" : "m_TentacleAimBlendSettings").objectReferenceValue = settings;
			SerializedProperty definition = PlayerAirAnimationSetup.FindDefinition(serializedCatalog, EPlayerAnimation.SpecialMoveStandby);
			definition.FindPropertyRelative(hasBall ? "m_BallTentacleClip" : "m_TentacleClip").objectReferenceValue = result.Clips[0];
			serializedCatalog.ApplyModifiedPropertiesWithoutUndo();
			AssetDatabase.SaveAssetIfDirty(catalog);

			TentacleMeshSettings meshSettings = AssetDatabase.LoadAssetAtPath<TentacleMeshSettings>("Assets/Animation/TentacleMeshSettings.asset");
			SerializedObject serializedMeshes = new SerializedObject(meshSettings);
			catalog.Get(EPlayerAnimation.SpecialMoveStandby).GetBinding(true, hasBall, out string statePath, out _);
			PlayerAirAnimationSetup.SetMesh(serializedMeshes, statePath, result.Mesh, result.Bounds, true);
			serializedMeshes.ApplyModifiedPropertiesWithoutUndo();
			AssetDatabase.SaveAssetIfDirty(meshSettings);
			PlayerAnimationCatalogSynchronizer.Synchronize(catalog);
			TentacleAimBlendVerification.Verify(result, hasBall);
		}
		finally { TentacleAimBlendBaker.Destroy(result); }
	}

	internal static PlayerAimBlendSettings SaveSettings(string name, float blendDuration, AnimationClip forward,
		AnimationClip backward, AnimationClip left, AnimationClip right)
	{
		if (!AssetDatabase.IsValidFolder(OutputFolder)) AssetDatabase.CreateFolder("Assets/Animation", "Generated");
		PlayerAimBlendSettings settings = ScriptableObject.CreateInstance<PlayerAimBlendSettings>();
		settings.name = name;
		SerializedObject serialized = new SerializedObject(settings);
		serialized.FindProperty("m_Forward").objectReferenceValue = forward;
		serialized.FindProperty("m_Backward").objectReferenceValue = backward;
		serialized.FindProperty("m_Left").objectReferenceValue = left;
		serialized.FindProperty("m_Right").objectReferenceValue = right;
		serialized.FindProperty("m_InputBlendDuration").floatValue = blendDuration;
		serialized.ApplyModifiedPropertiesWithoutUndo();
		return Save(settings, $"{OutputFolder}/{name}.asset");
	}

	internal static T Save<T>(T asset, string path) where T : Object
	{
		T existing = AssetDatabase.LoadAssetAtPath<T>(path);
		if (existing == null) { AssetDatabase.CreateAsset(asset, path); existing = asset; }
		else { EditorUtility.CopySerialized(asset, existing); EditorUtility.SetDirty(existing); Object.DestroyImmediate(asset); }
		AssetDatabase.SaveAssetIfDirty(existing);
		return existing;
	}

	internal static Mesh SaveMesh(Mesh mesh, string prefix)
	{
		TentacleAimBlendMeshAsset container = GetOrCreateMeshContainer(prefix);
		if (container.Mesh == null) AssetDatabase.AddObjectToAsset(mesh, container);
		else
		{
			EditorUtility.CopySerialized(mesh, container.Mesh);
			Object.DestroyImmediate(mesh);
			mesh = container.Mesh;
		}
		SerializedObject serialized = new SerializedObject(container);
		serialized.FindProperty("m_Mesh").objectReferenceValue = mesh;
		serialized.ApplyModifiedPropertiesWithoutUndo();
		EditorUtility.SetDirty(mesh);
		AssetDatabase.SaveAssetIfDirty(container);
		return mesh;
	}

	internal static TentacleAimBlendMeshAsset GetOrCreateMeshContainer(string prefix)
	{
		if (!AssetDatabase.IsValidFolder(OutputFolder)) AssetDatabase.CreateFolder("Assets/Animation", "Generated");
		string path = $"{OutputFolder}/{prefix}MeshData.asset";
		TentacleAimBlendMeshAsset container = AssetDatabase.LoadAssetAtPath<TentacleAimBlendMeshAsset>(path);
		if (container != null) return container;

		container = ScriptableObject.CreateInstance<TentacleAimBlendMeshAsset>();
		container.name = prefix + "MeshData";
		AssetDatabase.CreateAsset(container, path);
		return container;
	}

	private static void WriteResult(string text)
	{
		Directory.CreateDirectory("Logs"); File.WriteAllText("Logs/TentacleAimBlendResult.txt", text);
	}
}
