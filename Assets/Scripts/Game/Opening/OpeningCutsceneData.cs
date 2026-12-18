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

	public float StartNormalizedTime => Mathf.Min(m_StartNormalizedTime, m_EndNormalizedTime);
	public float EndNormalizedTime => Mathf.Max(m_StartNormalizedTime, m_EndNormalizedTime);
	public float EffectiveBlendRange => m_BlendRange > 0.0001f ? m_BlendRange : m_DefaultBlendRange;

	/// <summary>
	/// 指定進行度における上書きウェイト(0〜1)を計算します。
	/// </summary>
	public float EvaluateWeight(float normalizedTime)
	{
		float start = StartNormalizedTime;
		float end = EndNormalizedTime;
		if (end <= start || normalizedTime < start || normalizedTime > end)
		{
			return 0f;
		}

		float blend = EffectiveBlendRange;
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
	/// 前後の上書き区間との境界を跨ぐ場合も含めてウェイト(0〜1)を計算します。
	/// </summary>
	public float EvaluateTransitionWeight(float normalizedTime, float enterOverlapWidth, float exitOverlapWidth)
	{
		float start = StartNormalizedTime;
		float end = EndNormalizedTime;
		if (end <= start)
		{
			return 0f;
		}

		float enterHalf = enterOverlapWidth * 0.5f;
		float exitHalf = exitOverlapWidth * 0.5f;
		float activeStart = enterHalf > 0.0001f ? start - enterHalf : start;
		float activeEnd = exitHalf > 0.0001f ? end + exitHalf : end;
		if (normalizedTime < activeStart || normalizedTime > activeEnd)
		{
			return 0f;
		}

		float enterWeight = 1f;
		if (enterHalf > 0.0001f)
		{
			enterWeight = Mathf.Clamp01((normalizedTime - (start - enterHalf)) / enterOverlapWidth);
		}
		else if (start > 0.0001f)
		{
			float blend = Mathf.Min(EffectiveBlendRange, exitHalf > 0.0001f ? end - start : (end - start) * 0.5f);
			if (blend > 0.0001f)
			{
				enterWeight = Mathf.Clamp01((normalizedTime - start) / blend);
			}
		}

		float exitWeight = 1f;
		if (exitHalf > 0.0001f)
		{
			exitWeight = Mathf.Clamp01(((end + exitHalf) - normalizedTime) / exitOverlapWidth);
		}
		else if (end < 0.9999f)
		{
			float blend = Mathf.Min(EffectiveBlendRange, enterHalf > 0.0001f ? end - start : (end - start) * 0.5f);
			if (blend > 0.0001f)
			{
				exitWeight = Mathf.Clamp01((end - normalizedTime) / blend);
			}
		}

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
		return Evaluate(
			normalizedElapsed,
			mirrorAroundCenter,
			stageCenter,
			Quaternion.identity,
			false,
			out worldPosition,
			out worldRotation);
	}

	/// <summary>
	/// 正規化経過時間(0〜1)からカーブ適用済みのSpline評価位置・回転を算出します(垂直接線時の姿勢連続性維持対応)。
	/// </summary>
	public bool Evaluate(
		float normalizedElapsed,
		bool mirrorAroundCenter,
		Vector3 stageCenter,
		Quaternion previousRotation,
		bool hasPreviousRotation,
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

		m_Spline.Evaluate(splineT, out float3 rawPos, out float3 rawTangent, out float3 rawUp);
		Vector3 pos = (Vector3)rawPos;
		Vector3 tangent = (Vector3)rawTangent;
		if (tangent.sqrMagnitude <= 0.0001f)
		{
			tangent = EvaluateFallbackTangent(splineT);
		}

		worldPosition = OpeningCutsceneTransformUtility.ApplyMirrorPosition(pos, mirrorAroundCenter, stageCenter);
		Vector3 mirroredTangent = OpeningCutsceneTransformUtility.ApplyMirrorDirection(tangent, mirrorAroundCenter);
		Vector3 mirroredUp = OpeningCutsceneTransformUtility.ApplyMirrorDirection((Vector3)rawUp, mirrorAroundCenter);

		Quaternion baseRot = EvaluateBaseRotation(
			worldPosition,
			mirroredTangent,
			mirroredUp,
			previousRotation,
			hasPreviousRotation,
			mirrorAroundCenter,
			stageCenter);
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
		Vector3 splineUpDirection,
		Quaternion previousRotation,
		bool hasPreviousRotation,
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
			Vector3 forward = tangentDirection.normalized;
			Vector3 up = ResolveStableUpVector(forward, splineUpDirection, previousRotation, hasPreviousRotation);
			return Quaternion.LookRotation(forward, up);
		}

		return hasPreviousRotation ? previousRotation : Quaternion.identity;
	}

	private static Vector3 ResolveStableUpVector(
		Vector3 forward,
		Vector3 splineUpDirection,
		Quaternion previousRotation,
		bool hasPreviousRotation)
	{
		if (Vector3.Cross(forward, Vector3.up).sqrMagnitude > 0.001f)
		{
			return Vector3.up;
		}

		// 接線が垂直に近い場合、Vector3.up基準のLookRotationでYawが急反転しないよう安定な上軸を選ぶ
		if (hasPreviousRotation)
		{
			Vector3 prevUp = previousRotation * Vector3.up;
			Vector3 projectedPrevUp = Vector3.ProjectOnPlane(prevUp, forward);
			if (projectedPrevUp.sqrMagnitude > 0.001f)
			{
				return projectedPrevUp.normalized;
			}
		}

		if (splineUpDirection.sqrMagnitude > 0.0001f)
		{
			Vector3 projectedSplineUp = Vector3.ProjectOnPlane(splineUpDirection.normalized, forward);
			if (projectedSplineUp.sqrMagnitude > 0.001f)
			{
				return projectedSplineUp.normalized;
			}
		}

		return Vector3.Cross(forward, Vector3.forward).sqrMagnitude > 0.001f
			? Vector3.forward
			: Vector3.right;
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

		float totalWeight = 0f;
		Quaternion blendedOverride = Quaternion.identity;
		bool hasOverride = false;

		for (int i = 0; i < m_LookOverrides.Count; i++)
		{
			OpeningLookOverrideRange range = m_LookOverrides[i];
			if (range == null)
			{
				continue;
			}

			ResolveNeighborOverlapWidths(i, range, out float enterOverlap, out float exitOverlap);
			float weight = range.EvaluateTransitionWeight(splineT, enterOverlap, exitOverlap);
			if (weight <= 0.0001f)
			{
				continue;
			}

			Quaternion targetRot = range.EvaluateRotation(cameraPosition, mirrorAroundCenter, stageCenter);
			if (!hasOverride)
			{
				blendedOverride = targetRot;
				totalWeight = weight;
				hasOverride = true;
			}
			else
			{
				totalWeight += weight;
				blendedOverride = Quaternion.Slerp(blendedOverride, targetRot, weight / totalWeight);
			}
		}

		if (!hasOverride)
		{
			return baseRotation;
		}

		return Quaternion.Slerp(baseRotation, blendedOverride, Mathf.Clamp01(totalWeight));
	}

	private void ResolveNeighborOverlapWidths(
		int index,
		OpeningLookOverrideRange current,
		out float enterOverlapWidth,
		out float exitOverlapWidth)
	{
		enterOverlapWidth = 0f;
		exitOverlapWidth = 0f;

		float curStart = current.StartNormalizedTime;
		float curEnd = current.EndNormalizedTime;
		float curSpan = curEnd - curStart;
		if (curSpan <= 0.0001f)
		{
			return;
		}

		const float touchTolerance = 0.001f;
		for (int j = 0; j < m_LookOverrides.Count; j++)
		{
			if (j == index)
			{
				continue;
			}

			OpeningLookOverrideRange other = m_LookOverrides[j];
			if (other == null)
			{
				continue;
			}

			float otherStart = other.StartNormalizedTime;
			float otherEnd = other.EndNormalizedTime;
			float otherSpan = otherEnd - otherStart;
			if (otherSpan <= 0.0001f)
			{
				continue;
			}

			if (Mathf.Abs(otherEnd - curStart) <= touchTolerance)
			{
				float maxWidth = Mathf.Min(curSpan, otherSpan);
				float width = Mathf.Min(Mathf.Min(current.EffectiveBlendRange, other.EffectiveBlendRange), maxWidth);
				enterOverlapWidth = Mathf.Max(enterOverlapWidth, width);
			}

			if (Mathf.Abs(otherStart - curEnd) <= touchTolerance)
			{
				float maxWidth = Mathf.Min(curSpan, otherSpan);
				float width = Mathf.Min(Mathf.Min(current.EffectiveBlendRange, other.EffectiveBlendRange), maxWidth);
				exitOverlapWidth = Mathf.Max(exitOverlapWidth, width);
			}
		}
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
