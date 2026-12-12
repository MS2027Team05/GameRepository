using UnityEngine;

/// <summary>
/// Flat・Smooth Edgeを越える隣Triangle遷移とSmooth Normal補間を担当します。
/// </summary>
/// <remarks>
/// 主な処理の流れ:
/// 1. 共有Edgeを越えた位置から隣TriangleへCurrentTriangleを切り替えます。
/// 2. 旧Surface法線から新Surface法線への回転をSurfaceVelocityへ適用します。
/// 3. SurfaceVelocityを新しい面の接平面へ再投影します。
/// 4. Smooth EdgeではCorner NormalをBarycentric補間し、Ball中心Offsetを滑らかに変化させます。
/// 5. Convex Edge付近では幾何法線へ補間し、FaceとConvexの中心計算基準をそろえます。
///
/// MeshのTriangle分割を越えても速度と見た目の法線が不連続にならないことを目的とします。
/// </remarks>
public sealed partial class BallSurfaceSimulation
{
	/// <summary>
	/// Flat / Smooth Edgeを越えて隣Triangleへ移行します。
	/// </summary>
	/// <remarks>
	/// 既存のAdvanceSurfaceMotion内にあった処理を分離しただけで、
	/// 速度維持・法線回転・SurfacePoint更新の計算内容は変更しません。
	/// </remarks>
	private bool TryTransitionFlatOrSmoothEdge(
		Vector3 crossingPoint,
		Vector3 currentNormal,
		int neighborTriangleIndex,
		Vector3 neighborVertexA,
		Vector3 neighborNormal)
	{
		float surfaceSpeed =
			m_SurfaceVelocity.magnitude;

		Quaternion transitionRotation =
			Quaternion.FromToRotation(
				currentNormal,
				neighborNormal);

		Vector3 nextVelocity =
			transitionRotation *
				m_SurfaceVelocity;

		nextVelocity =
			Vector3.ProjectOnPlane(
				nextVelocity,
				neighborNormal);

		if (nextVelocity.sqrMagnitude <=
			m_MinimumCalculationValue *
				m_MinimumCalculationValue)
		{
			return false;
		}

		nextVelocity =
			nextVelocity.normalized *
				surfaceSpeed;

		m_CurrentTriangleIndex =
			neighborTriangleIndex;

		m_SurfaceVelocity =
			nextVelocity;

		m_SurfacePoint =
			ProjectPointToPlane(
				crossingPoint,
				neighborVertexA,
				neighborNormal);

		return true;
	}

	/// <summary>
	/// Triangle頂点に保存されたSmooth Normalを
	/// Barycentric補間し、現在位置のWorld Normalを取得します。
	/// </summary>
	private bool TryGetSmoothWorldNormal(
		int triangleIndex,
		Vector3 surfacePoint,
		out Vector3 surfaceNormal)
	{
		surfaceNormal =
			Vector3.zero;

		if (!TryGetTriangleWorldData(
			triangleIndex,
			out Vector3 vertexA,
			out Vector3 vertexB,
			out Vector3 vertexC,
			out Vector3 triangleNormal))
		{
			return false;
		}

		if (!TryCalculateBarycentric(
			surfacePoint,
			vertexA,
			vertexB,
			vertexC,
			out Vector3 barycentric))
		{
			return false;
		}

		m_MeshData.GetTriangleLocalCornerNormals(
			triangleIndex,
			out Vector3 localNormalA,
			out Vector3 localNormalB,
			out Vector3 localNormalC);

		Vector3 worldNormalA =
			TransformNormalToWorld(
				localNormalA);

		Vector3 worldNormalB =
			TransformNormalToWorld(
				localNormalB);

		Vector3 worldNormalC =
			TransformNormalToWorld(
				localNormalC);

		Vector3 interpolatedNormal =
			worldNormalA *
				barycentric.x +
			worldNormalB *
				barycentric.y +
			worldNormalC *
				barycentric.z;

		if (interpolatedNormal.sqrMagnitude <=
			m_MinimumCalculationValue *
				m_MinimumCalculationValue)
		{
			surfaceNormal =
				triangleNormal;

			return true;
		}

		surfaceNormal =
			interpolatedNormal.normalized;

		// Winding不整合や数値誤差で内向きになった場合は
		// 幾何Triangle法線と同じ側へそろえます。
		if (Vector3.Dot(
			surfaceNormal,
			triangleNormal) <
			0.0f)
		{
			surfaceNormal =
				-surfaceNormal;
		}

		surfaceNormal = BlendNormalNearConvexEdge(
			triangleIndex,
			surfacePoint,
			vertexA,
			vertexB,
			vertexC,
			surfaceNormal,
			triangleNormal);

		return true;
	}

	/// <summary>
	/// 有限Convex Edgeへ近づくにつれてSmooth Normalを幾何法線へ補間します。
	/// </summary>
	/// <remarks>
	/// FaceのWorld状態計算とConvex進入時で共通の法線を使用します。
	/// 通常のFlat / Smooth境界では補間を弱め、隣Faceとの段差を抑えます。
	/// Convexと他のEdgeが交わる頂点ではConvex進入の整合性を優先します。
	/// </remarks>
	private Vector3 BlendNormalNearConvexEdge(
		int triangleIndex,
		Vector3 surfacePoint,
		Vector3 vertexA,
		Vector3 vertexB,
		Vector3 vertexC,
		Vector3 smoothNormal,
		Vector3 triangleNormal)
	{
		// Convexを持たないTriangleでは従来の計算結果をそのまま使用します。
		bool convexAB = m_MeshData.GetEdgeType(triangleIndex, 0) == BallSurfaceMeshData.EEdgeType.Convex;
		bool convexBC = m_MeshData.GetEdgeType(triangleIndex, 1) == BallSurfaceMeshData.EEdgeType.Convex;
		bool convexCA = m_MeshData.GetEdgeType(triangleIndex, 2) == BallSurfaceMeshData.EEdgeType.Convex;
		if (!convexAB && !convexBC && !convexCA)
		{
			return smoothNormal;
		}

		float convexDistanceSquared = float.PositiveInfinity;
		float otherDistanceSquared = float.PositiveInfinity;
		for (int edgeIndex = 0; edgeIndex < 3; edgeIndex++)
		{
			Vector3 start = edgeIndex == 0 ? vertexA : edgeIndex == 1 ? vertexB : vertexC;
			Vector3 end = edgeIndex == 0 ? vertexB : edgeIndex == 1 ? vertexC : vertexA;
			bool isConvex = edgeIndex == 0 ? convexAB : edgeIndex == 1 ? convexBC : convexCA;
			Vector3 edge = end - start;
			float edgeLengthSquared = edge.sqrMagnitude;
			if (edgeLengthSquared <= m_MinimumCalculationValue * m_MinimumCalculationValue)
			{
				continue;
			}

			float projection = Mathf.Clamp01(Vector3.Dot(surfacePoint - start, edge) / edgeLengthSquared);
			float distanceSquared = (surfacePoint - (start + edge * projection)).sqrMagnitude;
			if (isConvex)
			{
				convexDistanceSquared = Mathf.Min(convexDistanceSquared, distanceSquared);
			}
			else
			{
				otherDistanceSquared = Mathf.Min(otherDistanceSquared, distanceSquared);
			}
		}

		// Edgeへの到達判定に使用する既存の位置許容誤差内では幾何法線を使用します。
		// 許容誤差自体は変更しません。
		float tolerance = m_TransitionPositionTolerance;
		if (convexDistanceSquared <= tolerance * tolerance)
		{
			return triangleNormal;
		}

		// 補間幅はWorld空間のボール半径を基準とし、Heightでは変化させません。
		float blendWidth = Mathf.Max(m_BallRadius, tolerance);
		float outerDistance = tolerance + blendWidth;
		if (convexDistanceSquared >= outerDistance * outerDistance)
		{
			return smoothNormal;
		}

		float convexDistance = Mathf.Sqrt(convexDistanceSquared) - tolerance;
		float blend = 1.0f - Mathf.SmoothStep(0.0f, 1.0f, convexDistance / blendWidth);
		if (!float.IsPositiveInfinity(otherDistanceSquared))
		{
			// 非Convex Edgeでは補間量を0に近づけ、通常の面間遷移に影響させません。
			float otherDistance = Mathf.Sqrt(otherDistanceSquared);
			blend *= Mathf.SmoothStep(0.0f, 1.0f, otherDistance / (otherDistance + convexDistance));
		}

		return Vector3.Lerp(smoothNormal, triangleNormal, blend).normalized;
	}

	/// <summary>
	/// 非一様Scaleにも対応してLocal NormalをWorldへ変換します。
	/// </summary>
	private Vector3 TransformNormalToWorld(
		Vector3 localNormal)
	{
		if (localNormal.sqrMagnitude <=
			Mathf.Epsilon)
		{
			return Vector3.zero;
		}

		Matrix4x4 normalMatrix =
			m_SurfaceSource.transform.worldToLocalMatrix.transpose;

		Vector3 worldNormal =
			normalMatrix.MultiplyVector(
				localNormal);

		if (worldNormal.sqrMagnitude <=
			Mathf.Epsilon)
		{
			return Vector3.zero;
		}

		return worldNormal.normalized;
	}
}
