using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Splines;

/// <summary>
/// オープニングカットシーンの基本的なカメラ向きの決定方式。
/// </summary>
public enum EOpeningLookMode
{
	SplineTangent = 0,
	BaseTarget = 1,
	FixedEuler = 2,
}

/// <summary>
/// カメラ移動パスの特定区間(正規化時間 0〜1)でカメラの向きを上書きする設定。
/// </summary>
[Serializable]
public class OpeningLookOverrideRange
{
	[Tooltip("向き上書きを開始する進行度(0〜1)")]
	[SerializeField, Range(0f, 1f)] private float m_StartNormalizedTime;

	[Tooltip("向き上書きを終了する進行度(0〜1)")]
	[SerializeField, Range(0f, 1f)] private float m_EndNormalizedTime;

	[Tooltip("入りと抜きのブレンド幅(正規化時間、0以下で既定値0.1)")]
	[SerializeField] private float m_BlendRange;

	[Tooltip("優先して注視する対象Transform(未設定時は下の固定回転角を使用)")]
	[SerializeField] private Transform m_LookTarget;

	[Tooltip("注視対象が未設定のときに使用するワールド回転角(Euler)")]
	[SerializeField] private Vector3 m_FallbackEulerAngles;

	private const float m_DefaultBlendRange = 0.1f;

	/// <summary>
	/// 指定進行度における上書きウェイト(0〜1)を計算します。
	/// </summary>
	public float EvaluateWeight(float normalizedTime)
	{
		float start = Mathf.Min(m_StartNormalizedTime, m_EndNormalizedTime);
		float end = Mathf.Max(m_StartNormalizedTime, m_EndNormalizedTime);
		if (end <= start)
		{
			return 0f;
		}

		if (normalizedTime < start || normalizedTime > end)
		{
			return 0f;
		}

		float blend = m_BlendRange > 0.0001f ? m_BlendRange : m_DefaultBlendRange;
		bool blendEnter = start > 0.0001f;
		bool blendExit = end < 0.9999f;

		if (!blendEnter && !blendExit)
		{
			return 1f;
		}

		float maxAllowedBlend = (blendEnter && blendExit) ? (end - start) * 0.5f : (end - start);
		blend = Mathf.Min(blend, maxAllowedBlend);
		if (blend <= 0.0001f)
		{
			return 1f;
		}

		float enterWeight = blendEnter ? Mathf.Clamp01((normalizedTime - start) / blend) : 1f;
		float exitWeight = blendExit ? Mathf.Clamp01((end - normalizedTime) / blend) : 1f;
		return Mathf.SmoothStep(0f, 1f, Mathf.Min(enterWeight, exitWeight));
	}

	/// <summary>
	/// 上書き時の目標回転を計算します。
	/// </summary>
	public Quaternion EvaluateRotation(Vector3 cameraPosition, bool mirrorAroundCenter, Vector3 stageCenter)
	{
		if (m_LookTarget != null)
		{
			Vector3 targetPos = OpeningCutsceneTransformUtility.ApplyMirrorPosition(
				m_LookTarget.position,
				mirrorAroundCenter,
				stageCenter);
			Vector3 direction = targetPos - cameraPosition;
			if (direction.sqrMagnitude > 0.0001f)
			{
				return Quaternion.LookRotation(direction.normalized, Vector3.up);
			}
		}

		Quaternion baseRot = Quaternion.Euler(m_FallbackEulerAngles);
		return OpeningCutsceneTransformUtility.ApplyMirrorRotation(baseRot, mirrorAroundCenter);
	}
}

/// <summary>
/// オープニングカットシーンの1区間(1本のSplineと向き・時間設定)を表します。
/// </summary>
[Serializable]
public class OpeningCutsceneSegment
{
	[Header("カメラ移動パス")]
	[Tooltip("カメラが移動するUnity SplinesのSplineContainer")]
	[SerializeField] private SplineContainer m_Spline;

	[Tooltip("この区間の再生時間(秒、0以下で既定値4.0秒)")]
	[SerializeField] private float m_Duration;

	[Tooltip("時間経過(0〜1)に対するSpline上の進行度カーブ(未設定時はSmoothStep)")]
	[SerializeField] private AnimationCurve m_ProgressCurve;

	[Tooltip("この区間のカメラFOV(0以下で既定値60)")]
	[SerializeField] private float m_FieldOfView;

	[Header("カメラの基本向き設定")]
	[SerializeField] private EOpeningLookMode m_BaseLookMode;

	[Tooltip("BaseTargetモード時に注視する対象Transform")]
	[SerializeField] private Transform m_BaseLookTarget;

	[Tooltip("FixedEulerモード時に使用するワールド回転角(Euler)")]
	[SerializeField] private Vector3 m_BaseFixedEulerAngles;

	[Tooltip("回転の追従スムージング時間(秒、0以下で補間遅延なし)")]
	[SerializeField] private float m_RotationSmoothTime;

	[Header("局所的な向き上書きリスト")]
	[SerializeField] private List<OpeningLookOverrideRange> m_LookOverrides;

	[Header("次区間への繋ぎ")]
	[Tooltip("ONにするとこの区間の終点で短いワイプを挟んで次の区間へ切り替えます")]
	[SerializeField] private bool m_UseWipeTransitionAfter;

	private const float m_DefaultDuration = 4.0f;
	private const float m_DefaultFov = 60.0f;

	public bool IsValid => m_Spline != null && m_Spline.Spline != null && m_Spline.Spline.Count >= 2;
	public float Duration => m_Duration > 0.05f ? m_Duration : m_DefaultDuration;
	public float FieldOfView => m_FieldOfView > 1.0f ? m_FieldOfView : m_DefaultFov;
	public float RotationSmoothTime => m_RotationSmoothTime > 0.001f ? m_RotationSmoothTime : 0f;
	public bool UseWipeTransitionAfter => m_UseWipeTransitionAfter;

	/// <summary>
	/// 正規化経過時間(0〜1)からカーブ適用済みのSpline評価位置・回転を算出します。
	/// </summary>
	public bool Evaluate(
		float normalizedElapsed,
		bool mirrorAroundCenter,
		Vector3 stageCenter,
		out Vector3 worldPosition,
		out Quaternion worldRotation)
	{
		if (!IsValid)
		{
			worldPosition = Vector3.zero;
			worldRotation = Quaternion.identity;
			return false;
		}

		float clampedElapsed = Mathf.Clamp01(normalizedElapsed);
		float splineT = EvaluateProgress(clampedElapsed);

		m_Spline.Evaluate(splineT, out float3 rawPos, out float3 rawTangent, out float3 _);
		Vector3 pos = (Vector3)rawPos;
		Vector3 tangent = (Vector3)rawTangent;
		if (tangent.sqrMagnitude <= 0.0001f)
		{
			tangent = EvaluateFallbackTangent(splineT);
		}

		worldPosition = OpeningCutsceneTransformUtility.ApplyMirrorPosition(pos, mirrorAroundCenter, stageCenter);
		Vector3 mirroredTangent = OpeningCutsceneTransformUtility.ApplyMirrorDirection(tangent, mirrorAroundCenter);

		Quaternion baseRot = EvaluateBaseRotation(worldPosition, mirroredTangent, mirrorAroundCenter, stageCenter);
		worldRotation = ApplyLookOverrides(splineT, worldPosition, baseRot, mirrorAroundCenter, stageCenter);
		return true;
	}

	private Vector3 EvaluateFallbackTangent(float splineT)
	{
		const float sampleDelta = 0.001f;
		float tA = Mathf.Max(0f, splineT - sampleDelta);
		float tB = Mathf.Min(1f, splineT + sampleDelta);
		if (tB <= tA)
		{
			return Vector3.forward;
		}

		m_Spline.Evaluate(tA, out float3 posA, out float3 _, out float3 _);
		m_Spline.Evaluate(tB, out float3 posB, out float3 _, out float3 _);
		Vector3 diff = (Vector3)(posB - posA);
		return diff.sqrMagnitude > 0.000001f ? diff.normalized : Vector3.forward;
	}

	private float EvaluateProgress(float normalizedElapsed)
	{
		if (m_ProgressCurve != null && m_ProgressCurve.length >= 2)
		{
			return Mathf.Clamp01(m_ProgressCurve.Evaluate(normalizedElapsed));
		}

		return Mathf.SmoothStep(0f, 1f, normalizedElapsed);
	}

	private Quaternion EvaluateBaseRotation(
		Vector3 cameraPosition,
		Vector3 tangentDirection,
		bool mirrorAroundCenter,
		Vector3 stageCenter)
	{
		switch (m_BaseLookMode)
		{
			case EOpeningLookMode.BaseTarget:
				if (m_BaseLookTarget != null)
				{
					Vector3 targetPos = OpeningCutsceneTransformUtility.ApplyMirrorPosition(
						m_BaseLookTarget.position,
						mirrorAroundCenter,
						stageCenter);
					Vector3 lookDir = targetPos - cameraPosition;
					if (lookDir.sqrMagnitude > 0.0001f)
					{
						return Quaternion.LookRotation(lookDir.normalized, Vector3.up);
					}
				}
				break;

			case EOpeningLookMode.FixedEuler:
				Quaternion fixedRot = Quaternion.Euler(m_BaseFixedEulerAngles);
				return OpeningCutsceneTransformUtility.ApplyMirrorRotation(fixedRot, mirrorAroundCenter);
		}

		if (tangentDirection.sqrMagnitude > 0.0001f)
		{
			return Quaternion.LookRotation(tangentDirection.normalized, Vector3.up);
		}

		return Quaternion.identity;
	}

	private Quaternion ApplyLookOverrides(
		float splineT,
		Vector3 cameraPosition,
		Quaternion baseRotation,
		bool mirrorAroundCenter,
		Vector3 stageCenter)
	{
		if (m_LookOverrides == null || m_LookOverrides.Count == 0)
		{
			return baseRotation;
		}

		Quaternion result = baseRotation;
		for (int i = 0; i < m_LookOverrides.Count; i++)
		{
			OpeningLookOverrideRange range = m_LookOverrides[i];
			if (range == null)
			{
				continue;
			}

			float weight = range.EvaluateWeight(splineT);
			if (weight <= 0.0001f)
			{
				continue;
			}

			Quaternion targetRot = range.EvaluateRotation(cameraPosition, mirrorAroundCenter, stageCenter);
			result = Quaternion.Slerp(result, targetRot, weight);
		}

		return result;
	}
}

/// <summary>
/// 複数の区間を連結して再生するカットシーンシーケンス定義。
/// 1要素のみ設定すれば1本の連続曲線として動作します。
/// </summary>
[Serializable]
public class OpeningCutsceneSequence
{
	[SerializeField] private List<OpeningCutsceneSegment> m_Segments;

	public int SegmentCount => m_Segments != null ? m_Segments.Count : 0;

	/// <summary>
	/// 有効なSpline区間を1つ以上保持しているかを返します。
	/// </summary>
	public bool HasAnyValidSegment()
	{
		if (m_Segments == null)
		{
			return false;
		}

		for (int i = 0; i < m_Segments.Count; i++)
		{
			if (m_Segments[i] != null && m_Segments[i].IsValid)
			{
				return true;
			}
		}

		return false;
	}

	/// <summary>
	/// 指定インデックスの有効な区間を取得します。
	/// </summary>
	public OpeningCutsceneSegment GetSegment(int index)
	{
		if (m_Segments == null || index < 0 || index >= m_Segments.Count)
		{
			return null;
		}

		return m_Segments[index];
	}
}

/// <summary>
/// 点対称反転計算のための座標・回転変換ヘルパー。
/// </summary>
internal static class OpeningCutsceneTransformUtility
{
	private static readonly Quaternion m_HalfTurnY = Quaternion.Euler(0f, 180f, 0f);

	public static Vector3 ApplyMirrorPosition(Vector3 position, bool mirrorAroundCenter, Vector3 stageCenter)
	{
		if (!mirrorAroundCenter)
		{
			return position;
		}

		Vector3 offset = position - stageCenter;
		return stageCenter + (m_HalfTurnY * offset);
	}

	public static Vector3 ApplyMirrorDirection(Vector3 direction, bool mirrorAroundCenter)
	{
		return mirrorAroundCenter ? (m_HalfTurnY * direction) : direction;
	}

	public static Quaternion ApplyMirrorRotation(Quaternion rotation, bool mirrorAroundCenter)
	{
		return mirrorAroundCenter ? (m_HalfTurnY * rotation) : rotation;
	}
}
