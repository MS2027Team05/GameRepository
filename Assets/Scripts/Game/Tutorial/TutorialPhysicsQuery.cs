using UnityEngine;

/// <summary>
/// Hostの物理実体を残したまま、操作中の接地・照準・カメラ検索から他人を除外します。
/// 通常試合では従来と同じPhysics APIを使用します。
/// </summary>
internal static class TutorialPhysicsQuery
{
	private static readonly RaycastHit[] m_HitBuffer = new RaycastHit[32];
	private static readonly Collider[] m_OverlapBuffer = new Collider[64];

	public static bool IsHiddenCollider(Collider collider)
	{
		MatchManager match = MatchManager.Instance;
		return match != null && match.ShouldIgnoreTutorialCollider(collider);
	}

	public static bool Raycast(Vector3 origin, Vector3 direction, out RaycastHit hit,
		float distance, int mask, QueryTriggerInteraction query = QueryTriggerInteraction.UseGlobal)
	{
		return Raycast(new Ray(origin, direction), out hit, distance, mask, query);
	}

	public static bool Raycast(Ray ray, out RaycastHit hit, float distance, int mask,
		QueryTriggerInteraction query = QueryTriggerInteraction.UseGlobal)
	{
		if (!Physics.Raycast(ray, out hit, distance, mask, query)) return false;
		if (!IsHiddenCollider(hit.collider)) return true;

		int count = Physics.RaycastNonAlloc(ray, m_HitBuffer, distance, mask, query);
		// バッファ満杯の場合に限り全候補を取得し、地形を取りこぼさないようにします。
		if (count == m_HitBuffer.Length)
		{
			RaycastHit[] hits = Physics.RaycastAll(ray, distance, mask, query);
			return FindNearest(hits, hits.Length, out hit);
		}
		return FindNearest(m_HitBuffer, count, out hit);
	}

	public static bool SphereCast(Vector3 origin, float radius, Vector3 direction,
		out RaycastHit hit, float distance, int mask,
		QueryTriggerInteraction query = QueryTriggerInteraction.UseGlobal)
	{
		if (!Physics.SphereCast(origin, radius, direction, out hit, distance, mask, query)) return false;
		if (!IsHiddenCollider(hit.collider)) return true;

		int count = Physics.SphereCastNonAlloc(origin, radius, direction, m_HitBuffer, distance, mask, query);
		if (count == m_HitBuffer.Length)
		{
			RaycastHit[] hits = Physics.SphereCastAll(origin, radius, direction, distance, mask, query);
			return FindNearest(hits, hits.Length, out hit);
		}
		return FindNearest(m_HitBuffer, count, out hit);
	}

	public static int OverlapSphereNonAlloc(Vector3 origin, float radius, Collider[] results,
		int mask, QueryTriggerInteraction query)
	{
		MatchManager match = MatchManager.Instance;
		if (match == null || !match.IsTutorialIsolationActive)
			return Physics.OverlapSphereNonAlloc(origin, radius, results, mask, query);

		int count = Physics.OverlapSphereNonAlloc(origin, radius, m_OverlapBuffer, mask, query);
		Collider[] source = m_OverlapBuffer;
		if (count == m_OverlapBuffer.Length)
		{
			source = Physics.OverlapSphere(origin, radius, mask, query);
			count = source.Length;
		}
		int written = 0;
		for (int i = 0; i < count && written < results.Length; i++)
		{
			Collider collider = source[i];
			if (collider != null && !IsHiddenCollider(collider)) results[written++] = collider;
		}
		return written;
	}

	private static bool FindNearest(RaycastHit[] hits, int count, out RaycastHit nearest)
	{
		nearest = default;
		float bestDistance = float.PositiveInfinity;
		bool found = false;
		for (int i = 0; i < count; i++)
		{
			RaycastHit candidate = hits[i];
			if (candidate.collider == null || IsHiddenCollider(candidate.collider) ||
				candidate.distance >= bestDistance) continue;
			bestDistance = candidate.distance;
			nearest = candidate;
			found = true;
		}
		return found;
	}
}
