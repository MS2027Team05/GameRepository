using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 共通化の検証後に派生アセットを保存し、非所持時の通常待機だけへ接続します。
/// </summary>
public static class TentacleAimBlendSetup
{
	public static string OutputFolder => "Assets/Animation/Generated";

	[MenuItem("Tools/Animation/Build Tentacle Aim Blend")]
	public static void Run()
	{
		TentacleAimBlendBaker.Result result = null;
		try
		{
			result = TentacleAimBlendBaker.Bake();
			PlayerAnimationCatalog catalog = AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
			if (catalog == null || catalog.AimBlendSettings == null) throw new InvalidOperationException("身体側の方向設定が見つかりません。");
			if (!AssetDatabase.IsValidFolder(OutputFolder)) AssetDatabase.CreateFolder("Assets/Animation", "Generated");
			result.Mesh = SaveMesh(result.Mesh);
			for (int index = 0; index < result.Clips.Length; index++)
				result.Clips[index] = Save(result.Clips[index], $"{OutputFolder}/TentacleAimBlend_{index}.anim");
			PlayerAimBlendSettings settings = ScriptableObject.CreateInstance<PlayerAimBlendSettings>();
			settings.name = "TentacleAimBlendSettings";
			SerializedObject serializedSettings = new SerializedObject(settings);
			string[] directions = { "m_Forward", "m_Backward", "m_Left", "m_Right" };
			for (int index = 0; index < directions.Length; index++) serializedSettings.FindProperty(directions[index]).objectReferenceValue = result.Clips[index + 1];
			serializedSettings.FindProperty("m_InputBlendDuration").floatValue = catalog.AimBlendSettings.InputBlendDuration;
			serializedSettings.ApplyModifiedPropertiesWithoutUndo();
			settings = Save(settings, OutputFolder + "/TentacleAimBlendSettings.asset");

			SerializedObject serializedCatalog = new SerializedObject(catalog);
			serializedCatalog.FindProperty("m_TentacleAimBlendSettings").objectReferenceValue = settings;
			SerializedProperty definitions = serializedCatalog.FindProperty("m_Animations");
			for (int index = 0; index < definitions.arraySize; index++)
			{
				SerializedProperty definition = definitions.GetArrayElementAtIndex(index);
				if (definition.FindPropertyRelative("m_Animation").intValue == (int)EPlayerAnimation.SpecialMoveStandby)
					definition.FindPropertyRelative("m_TentacleClip").objectReferenceValue = result.Clips[0];
			}
			serializedCatalog.ApplyModifiedPropertiesWithoutUndo();
			AssetDatabase.SaveAssetIfDirty(catalog);
			TentacleMeshSettings meshSettings = AssetDatabase.LoadAssetAtPath<TentacleMeshSettings>("Assets/Animation/TentacleMeshSettings.asset");
			SerializedObject serializedMeshes = new SerializedObject(meshSettings);
			SerializedProperty entries = serializedMeshes.FindProperty("m_Entries");
			string statePath = catalog.Get(EPlayerAnimation.SpecialMoveStandby).TentacleState;
			bool found = false;
			for (int index = 0; index < entries.arraySize; index++)
			{
				SerializedProperty entry = entries.GetArrayElementAtIndex(index);
				if (entry.FindPropertyRelative("m_StatePath").stringValue != statePath) continue;
				entry.FindPropertyRelative("m_Mesh").objectReferenceValue = result.Mesh;
				entry.FindPropertyRelative("m_LocalBounds").boundsValue = result.Bounds;
				entry.FindPropertyRelative("m_NormalizeBlendShapeWeights").boolValue = true;
				found = true;
			}
			if (!found) throw new InvalidOperationException("通常待機の触手メッシュ設定が見つかりません。");
			serializedMeshes.ApplyModifiedPropertiesWithoutUndo();
			AssetDatabase.SaveAssetIfDirty(meshSettings);
			PlayerAnimationCatalogSynchronizer.Synchronize(catalog);
			TentacleAimBlendVerification.Verify(result);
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
		finally { if (result != null) TentacleAimBlendBaker.Destroy(result); }
	}

	private static T Save<T>(T asset, string path) where T : Object
	{
		T existing = AssetDatabase.LoadAssetAtPath<T>(path);
		if (existing == null) { AssetDatabase.CreateAsset(asset, path); existing = asset; }
		else { EditorUtility.CopySerialized(asset, existing); EditorUtility.SetDirty(existing); Object.DestroyImmediate(asset); }
		AssetDatabase.SaveAssetIfDirty(existing);
		return existing;
	}

	private static Mesh SaveMesh(Mesh mesh)
	{
		string path = OutputFolder + "/TentacleAimBlendMeshData.asset";
		TentacleAimBlendMeshAsset container = AssetDatabase.LoadAssetAtPath<TentacleAimBlendMeshAsset>(path);
		if (container == null)
		{
			container = ScriptableObject.CreateInstance<TentacleAimBlendMeshAsset>();
			container.name = "TentacleAimBlendMeshData";
			AssetDatabase.CreateAsset(container, path);
		}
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

	private static void WriteResult(string text)
	{
		Directory.CreateDirectory("Logs"); File.WriteAllText("Logs/TentacleAimBlendResult.txt", text);
	}
}
