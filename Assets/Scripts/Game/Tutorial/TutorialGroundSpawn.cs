using UnityEngine;

/// <summary>
/// 目印の近傍にあるチュートリアル地形だけを検索し、カプセルの足元が面に接する位置を求めます。
/// </summary>
internal static class TutorialGroundSpawn
{
	private const float m_SurfaceClearance = 0.02f;

	public static bool TryResolve(Transform stage, TutorialStep step, CapsuleCollider capsule,
		LayerMask groundMask, float searchRadius, out Vector3 position, out Quaternion rotation)
	{
		Transform spawn = step.PlayerSpawnPoint;
		position = spawn.position;
		rotation = spawn.rotation;
		if (capsule == null || searchRadius <= 0f || groundMask.value == 0) return false;

		// まず目印のUp方向を基準に地面を探します。MeshColliderにも対応します。
		Vector3 up = spawn.up;
		Vector3 origin = spawn.position + up * searchRadius;
		float bestDistance = float.PositiveInfinity;
		foreach (RaycastHit hit in Physics.RaycastAll(origin, -up, searchRadius * 2f,
			groundMask, QueryTriggerInteraction.Ignore))
		{
			if (!IsStageGround(stage, hit.collider) || Vector3.Dot(hit.normal, up) <= 0f) continue;
			Consider(stage, groundMask, step, capsule, hit.point, hit.normal, searchRadius,
				ref bestDistance, ref position, ref rotation);
		}
		if (!float.IsPositiveInfinity(bestDistance)) return true;

		// 真下に面がない場合だけ、周辺のプリミティブ/凸Meshの最近接表面を利用します。
		// 非凸MeshはClosestPointの対象外なので、上のRaycastで扱います。
		foreach (Collider ground in Physics.OverlapSphere(spawn.position, searchRadius,
			groundMask, QueryTriggerInteraction.Ignore))
		{
			if (!IsStageGround(stage, ground) ||
				!(ground is BoxCollider || ground is SphereCollider || ground is CapsuleCollider ||
					ground is MeshCollider mesh && mesh.convex)) continue;

			Vector3 point = ground.ClosestPoint(spawn.position);
			Vector3 toSpawn = spawn.position - point;
			if (toSpawn.sqrMagnitude <= 0.000001f) continue;
			Vector3 normal = toSpawn.normalized;
			if (ground.Raycast(new Ray(point + normal * 0.05f, -normal), out RaycastHit hit, 0.1f))
			{
				point = hit.point;
				normal = hit.normal;
			}
			Consider(stage, groundMask, step, capsule, point, normal, searchRadius,
				ref bestDistance, ref position, ref rotation);
		}
		return !float.IsPositiveInfinity(bestDistance);
	}

	private static bool IsStageGround(Transform stage, Collider ground)
	{
		return ground != null && (ground.transform == stage || ground.transform.IsChildOf(stage));
	}

	private static void Consider(Transform stage, LayerMask groundMask, TutorialStep step, CapsuleCollider capsule, Vector3 point, Vector3 normal,
		float searchRadius, ref float bestDistance, ref Vector3 position, ref Quaternion rotation)
	{
		Transform spawn = step.PlayerSpawnPoint;
		float distance = (point - spawn.position).sqrMagnitude;
		if (distance > searchRadius * searchRadius || distance >= bestDistance ||
			normal.sqrMagnitude <= 0.000001f) return;
		normal.Normalize();

		Quaternion candidateRotation = Quaternion.FromToRotation(spawn.up, normal) * spawn.rotation;
		Vector3 scale = capsule.transform.lossyScale;
		Vector3 absScale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
		// 既存PlayerのカプセルはY軸ですが、各directionの法線方向への支持距離も扱います。
		Vector3 axis = capsule.direction == 0 ? Vector3.right : capsule.direction == 2 ? Vector3.forward : Vector3.up;
		float axisScale = capsule.direction == 0 ? absScale.x : capsule.direction == 2 ? absScale.z : absScale.y;
		float radialScale = capsule.direction == 0 ? Mathf.Max(absScale.y, absScale.z) :
			capsule.direction == 2 ? Mathf.Max(absScale.x, absScale.y) : Mathf.Max(absScale.x, absScale.z);
		float radius = capsule.radius * radialScale;
		float cylinderHalf = Mathf.Max(0f, capsule.height * axisScale * 0.5f - radius);
		float support = radius + cylinderHalf * Mathf.Abs(Vector3.Dot(candidateRotation * axis, normal));
		Vector3 centerOffset = candidateRotation * Vector3.Scale(capsule.center, scale);
		Vector3 candidate = point + normal * (support + m_SurfaceClearance) - centerOffset;
		if (!step.Contains(candidate)) return;

		// 壁際などで別のGroundにめり込む候補は除外します。
		Vector3 center = candidate + centerOffset;
		Vector3 segment = candidateRotation * axis * cylinderHalf;
		foreach (Collider overlap in Physics.OverlapCapsule(center - segment, center + segment,
			radius, groundMask, QueryTriggerInteraction.Ignore))
		{
			if (IsStageGround(stage, overlap)) return;
		}

		position = candidate;
		rotation = candidateRotation;
		bestDistance = distance;
	}
}
