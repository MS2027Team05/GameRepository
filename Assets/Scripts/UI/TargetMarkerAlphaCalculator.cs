using UnityEngine;

/// <summary>
/// ターゲットUIのスクリーン投影結果を保持します。
/// </summary>
public readonly struct TargetMarkerScreenProjection
{
	public Vector3 ScreenPosition { get; }
	public Rect CameraRect { get; }
	public bool IsBehindCamera { get; }
	public bool IsOffScreen { get; }

	/// <summary>
	/// 投影結果を初期化します。
	/// </summary>
	public TargetMarkerScreenProjection(
		Vector3 screenPosition,
		Rect cameraRect,
		bool isBehindCamera,
		bool isOffScreen)
	{
		ScreenPosition = screenPosition;
		CameraRect = cameraRect;
		IsBehindCamera = isBehindCamera;
		IsOffScreen = isOffScreen;
	}
}

/// <summary>
/// ワールドターゲットUIの投影判定と滑らかな透明度計算を行います。
/// </summary>
public static class TargetMarkerAlphaCalculator
{
	/// <summary>
	/// ワールド座標をカメラのスクリーン座標へ投影し、画面内外の判定結果を返します。
	/// </summary>
	public static TargetMarkerScreenProjection ProjectToScreen(
		Camera targetCamera,
		Vector3 worldPosition)
	{
		if (targetCamera == null)
		{
			return new TargetMarkerScreenProjection(
				Vector3.zero,
				Rect.zero,
				true,
				true);
		}

		Vector3 screenPosition = targetCamera.WorldToScreenPoint(worldPosition);
		Rect cameraRect = targetCamera.pixelRect;
		bool isBehindCamera = screenPosition.z <= 0f;
		bool isOutsideScreen =
			screenPosition.x < cameraRect.xMin ||
			screenPosition.x > cameraRect.xMax ||
			screenPosition.y < cameraRect.yMin ||
			screenPosition.y > cameraRect.yMax;

		return new TargetMarkerScreenProjection(
			screenPosition,
			cameraRect,
			isBehindCamera,
			isBehindCamera || isOutsideScreen);
	}

	/// <summary>
	/// スクリーン中央からの距離比率に応じてゴールUIの透明度を滑らかに計算します。
	/// 画面外の場合は1.0を返します。
	/// </summary>
	public static float CalculateGoalAlpha(
		in TargetMarkerScreenProjection projection,
		float minAlphaRadiusRatio,
		float fullAlphaRadiusRatio,
		float minAlpha)
	{
		if (projection.IsOffScreen)
		{
			return 1f;
		}

		float referenceLength = Mathf.Min(
			projection.CameraRect.width,
			projection.CameraRect.height);

		if (referenceLength <= 0f)
		{
			return 1f;
		}

		Vector2 center = projection.CameraRect.center;
		Vector2 offsetFromCenter = new Vector2(
			projection.ScreenPosition.x - center.x,
			projection.ScreenPosition.y - center.y);

		float innerRadiusPx = referenceLength * Mathf.Max(0f, minAlphaRadiusRatio);
		float outerRadiusPx = referenceLength * Mathf.Max(0f, fullAlphaRadiusRatio);

		return EvaluateSmoothAlpha(
			offsetFromCenter.sqrMagnitude,
			innerRadiusPx,
			outerRadiusPx,
			minAlpha);
	}

	/// <summary>
	/// カメラと対象との距離に応じてボールUIの透明度を滑らかに計算します。
	/// 画面外の場合は1.0を返します。
	/// </summary>
	public static float CalculateBallAlpha(
		in TargetMarkerScreenProjection projection,
		Vector3 cameraPosition,
		Vector3 targetPosition,
		float minAlphaDistance,
		float fadeStartDistance,
		float minAlpha)
	{
		if (projection.IsOffScreen)
		{
			return 1f;
		}

		float sqrDistance = (targetPosition - cameraPosition).sqrMagnitude;

		return EvaluateSmoothAlpha(
			sqrDistance,
			minAlphaDistance,
			fadeStartDistance,
			minAlpha);
	}

	private static float EvaluateSmoothAlpha(
		float sqrDistance,
		float innerThreshold,
		float outerThreshold,
		float minAlpha)
	{
		float clampedMinAlpha = Mathf.Clamp01(minAlpha);
		float clampedInner = Mathf.Max(0f, innerThreshold);
		float clampedOuter = Mathf.Max(clampedInner, outerThreshold);

		if (sqrDistance <= clampedInner * clampedInner)
		{
			return clampedMinAlpha;
		}

		if (clampedOuter <= clampedInner || sqrDistance >= clampedOuter * clampedOuter)
		{
			return 1f;
		}

		float distance = Mathf.Sqrt(sqrDistance);
		float t = (distance - clampedInner) / (clampedOuter - clampedInner);
		return Mathf.SmoothStep(clampedMinAlpha, 1f, t);
	}
}
