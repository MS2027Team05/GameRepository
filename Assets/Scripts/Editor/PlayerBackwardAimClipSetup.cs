using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 後退待機素材の共通する前後移動を取り除き、方向ブレンド用クリップを更新します。
/// </summary>
public static class PlayerBackwardAimClipSetup
{
	private const string m_SourcePath = "Assets/Models/Player/SpecilMove_Successor_Standby.fbx";
	private const string m_OutputPath = "Assets/Animation/Generated/PlayerBackwardAimStandby.anim";
	private const string m_JointPath = "Rig:rig/Rig:jnt_org/Rig:Loot_jnt/";
	private const float m_EndpointTolerance = 0.01f;

	[MenuItem("Tools/Animation/Build Player Backward Aim Clip")]
	public static void Run()
	{
		PlayerAnimationCatalog catalog = AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
		if (catalog == null || catalog.AimBlendSettings == null)
			throw new InvalidOperationException("身体側の方向ブレンド設定が見つかりません。");

		AnimationClip source = AssetDatabase.LoadAllAssetsAtPath(m_SourcePath).OfType<AnimationClip>()
			.Single(clip => !clip.name.StartsWith("__preview__", StringComparison.Ordinal));
		AnimationClip corrected = CreateInPlaceClip(source);
		AnimationClip saved = AssetDatabase.LoadAssetAtPath<AnimationClip>(m_OutputPath);
		if (saved == null)
		{
			AssetDatabase.CreateAsset(corrected, m_OutputPath);
			saved = corrected;
		}
		else
		{
			EditorUtility.CopySerialized(corrected, saved);
			UnityEngine.Object.DestroyImmediate(corrected);
			EditorUtility.SetDirty(saved);
		}
		AssetDatabase.SaveAssetIfDirty(saved);

		SerializedObject settings = new SerializedObject(catalog.AimBlendSettings);
		settings.FindProperty("m_Backward").objectReferenceValue = saved;
		settings.ApplyModifiedProperties();
		AssetDatabase.SaveAssetIfDirty(catalog.AimBlendSettings);
		PlayerAnimationCatalogSynchronizer.Synchronize(catalog);
		Debug.Log("後退待機の派生クリップを生成し、身体の方向ブレンドへ登録しました。");
	}

	private static AnimationClip CreateInPlaceClip(AnimationClip source)
	{
		string[] joints = { "Rig:spine_C0_0_jnt", "Rig:Join_Tentacl_01", "Rig:Join_Device_Body_01" };
		EditorCurveBinding[] bindings = joints.Select(joint =>
			EditorCurveBinding.FloatCurve(m_JointPath + joint, typeof(Transform), "m_LocalPosition.z")).ToArray();
		AnimationCurve[] curves = bindings.Select(binding => AnimationUtility.GetEditorCurve(source, binding)).ToArray();
		if (source.length <= 0f || curves.Any(curve => curve == null || curve.length < 2))
			throw new InvalidOperationException("後退待機の移動カーブを取得できません。");

		float displacement = GetDisplacement(curves[0], source.length);
		if (curves.Any(curve => Mathf.Abs(GetDisplacement(curve, source.length) - displacement) > m_EndpointTolerance))
			throw new InvalidOperationException("背骨と取り付け位置の前後移動量が一致しません。素材のカーブを確認してください。");

		AnimationClip corrected = UnityEngine.Object.Instantiate(source);
		corrected.name = "PlayerBackwardAimStandby";
		float driftPerSecond = displacement / source.length;
		for (int index = 0; index < curves.Length; index++)
		{
			AnimationCurve curve = curves[index];
			Keyframe[] keys = curve.keys;
			for (int key = 0; key < keys.Length; key++)
			{
				keys[key].value -= driftPerSecond * keys[key].time;
				keys[key].inTangent -= driftPerSecond;
				keys[key].outTangent -= driftPerSecond;
			}
			AnimationCurve adjusted = new AnimationCurve(keys) { preWrapMode = curve.preWrapMode, postWrapMode = curve.postWrapMode };
			AnimationUtility.SetEditorCurve(corrected, bindings[index], adjusted);
		}
		return corrected;
	}

	private static float GetDisplacement(AnimationCurve curve, float duration) => curve.Evaluate(duration) - curve.Evaluate(0f);
}
