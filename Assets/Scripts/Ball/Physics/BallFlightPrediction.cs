using UnityEngine;

/// <summary>
/// 通常投球の表示用に、手離れから同期座標に合流するまでの短い軌道を作ります。
/// 壁の探索は投球時だけ行い、描画中は指定された時刻の位置を返します。
/// Rigidbodyや試合の状態は変更しません。
/// </summary>
internal sealed class BallFlightPrediction
{
	// 最初の直線と、通常の壁で最大2回反射した後の直線を保持します。
	private readonly Segment[] m_Segments = new Segment[3];
	private int m_Count;
	private int m_ObstacleMask;
	private float m_Deceleration;

	private struct Segment
	{
		public Vector3 m_Origin;
		public Vector3 m_Direction;
		public Vector3 m_HitNormal;
		public float m_StartTime;
		public float m_Speed;
		public float m_Distance;
	}

	/// <summary>
	/// 直線ごとに最初に接触する球の中心を求め、反射速度を次の区間の初速にします。
	/// 通常の壁以外では接触位置までを予測し、その先は同期結果に任せます。
	/// </summary>
	public void Build(BallPhysicsController physics, Vector3 origin, Vector3 direction,
		float speed, float radius, float duration)
	{
		if (m_ObstacleMask == 0) m_ObstacleMask = LayerMask.GetMask("Default", "Ground", "BallSurface");
		m_Deceleration = physics != null ? physics.FlightDeceleration : 0f;
		m_Count = 0;
		float time = 0f;
		while (m_Count < m_Segments.Length)
		{
			Segment segment = new Segment
			{
				m_Origin = origin,
				m_Direction = direction,
				m_Speed = speed,
				m_StartTime = time,
				m_Distance = DistanceAt(speed, duration - time)
			};
			RaycastHit hit = default;
			bool blocked = radius > 0f && Physics.SphereCast(origin, radius, direction, out hit,
				segment.m_Distance, m_ObstacleMask, QueryTriggerInteraction.Ignore);
			if (blocked)
			{
				segment.m_Distance = hit.distance;
				segment.m_HitNormal = hit.normal;
			}
			m_Segments[m_Count++] = segment;
			if (!blocked || physics == null || m_Count == m_Segments.Length || hit.distance <= 0f) return;

			// 等減速時の速度と平均速度から、壁に到達する時刻を求めます。
			float impactSpeed = Mathf.Sqrt(Mathf.Max(0f, speed * speed - 2f * m_Deceleration * hit.distance));
			if (impactSpeed <= 0f || !physics.TryPredictWallBounce(hit, direction * impactSpeed, out Vector3 velocity)) return;
			time += 2f * hit.distance / (speed + impactSpeed);
			if (time >= duration) return;

			origin += direction * hit.distance;
			speed = velocity.magnitude;
			direction = velocity / speed;
		}
	}

	/// <summary>
	/// 反射後は接触点を起点にします。投球時の方向による距離制限は引き継ぎません。
	/// </summary>
	private Vector3 PositionAt(float time, out int index)
	{
		index = m_Count - 1;
		while (index > 0 && time < m_Segments[index].m_StartTime) index--;
		Segment segment = m_Segments[index];
		float distance = DistanceAt(segment.m_Speed, Mathf.Max(0f, time - segment.m_StartTime));
		return segment.m_Origin + segment.m_Direction * Mathf.Min(distance, segment.m_Distance);
	}

	/// <summary>
	/// 反射の前後を直線で結ばず、軌道上の時刻を徐々に合わせます。
	/// 同期本体と同じ時刻で比較した誤差を加え、補正で壁の奥へ押し込まないようにします。
	/// </summary>
	public Vector3 Evaluate(float elapsed, float delay, float blend, Vector3 actual)
	{
		Vector3 position = PositionAt(elapsed - delay * blend, out int index);
		if (blend <= 0f) return position;

		Vector3 expected = PositionAt(elapsed - delay, out _);
		position += (actual - expected) * blend;
		if (index > 0) LimitCorrection(ref position, actual, m_Segments[index - 1]);
		LimitCorrection(ref position, actual, m_Segments[index]);
		return position;
	}

	// 制限するのは接触面に対する奥行きだけです。壁に沿った移動は妨げません。
	// 本体が既に面を越えている場合も、本体との合流時に新たな段差を作りません。
	private static void LimitCorrection(ref Vector3 position, Vector3 actual, Segment segment)
	{
		Vector3 normal = segment.m_HitNormal;
		if (normal.sqrMagnitude == 0f) return;
		Vector3 contactCenter = segment.m_Origin + segment.m_Direction * segment.m_Distance;
		float limit = Mathf.Min(0f, Vector3.Dot(actual - contactCenter, normal));
		float depth = Vector3.Dot(position - contactCenter, normal);
		if (depth < limit) position += normal * (limit - depth);
	}

	private float DistanceAt(float speed, float time)
	{
		if (m_Deceleration > 0f) time = Mathf.Min(time, speed / m_Deceleration);
		return (speed - 0.5f * m_Deceleration * time) * time;
	}
}
