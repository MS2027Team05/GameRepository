using UnityEngine;

/// <summary>
/// Clientで通常投球の手離れから最初の飛翔座標が届くまでの動きを補います。
/// VisualRootだけを動かし、ボール本体の座標、速度、衝突判定は変更しません。
/// </summary>
public partial class BallController
{
	// 時間は秒単位です。同期が遅れても、先行して描く距離は最初の150ms分までに抑えます。
	private const float m_MaxMovementWait = 0.15f;
	// 待ち時間の4倍を目安に合流し、短い通信遅延でも急に本体へ戻らないようにします。
	private const float m_MinBlendDuration = 0.16f;
	private const float m_MaxBlendDuration = 0.45f;
	private const float m_MaxPredictionTime = m_MaxMovementWait + m_MaxBlendDuration;
	// 射出位置や本体と1cm以内の差は、同じ位置として扱います。
	private const float m_AlignmentDistance = 0.01f;
	private const float m_AlignmentDistanceSquared = m_AlignmentDistance * m_AlignmentDistance;

	private struct ThrowFlightVisual
	{
		public Vector3 m_Origin;
		public Vector3 m_Direction;
		public double m_StartedAt;
		public float m_FirstMovementTime;
		public float m_ReturnStartedAt;
		public bool m_AtOrigin;
		public bool m_WasAligned;
	}

	private readonly BallFlightPrediction m_FlightPrediction = new BallFlightPrediction();
	private ThrowFlightVisual? m_ThrowFlight;

	/// <summary>
	/// 通知姿勢と親子解除の両方が届いても、飛び始めの位置と時計は一度だけ設定します。
	/// </summary>
	private void BeginThrowFlightVisual(PlayerBallCarrier holder, Vector3 origin)
	{
		if (IsServer || m_ThrowFlight.HasValue || m_VisualRoot == null || IsMatchPaused ||
			holder.ThrowAnimation == null || holder.ThrowAnimation.ThrowVersion == m_ThrowVersionAtPickup ||
			!holder.TryTakeThrowAim(out Vector3 direction, out Vector3? target)) return;

		if (target.HasValue) direction = ResolveThrowDirection(origin, direction, target.Value);
		if (!TryGetRespawnSphere(out _, out float radius, out _)) radius = 0f;
		m_FlightPrediction.Build(m_BallPhysics, origin, direction, m_ShootPower, radius, m_MaxPredictionTime);
		m_ThrowFlight = new ThrowFlightVisual
		{
			m_Origin = origin,
			m_Direction = direction,
			m_StartedAt = Time.timeAsDouble
		};
	}

	/// <summary>
	/// 手離れ直後は初速と減速量から表示位置を求めます。
	/// 本体が動き始めたら、待ち時間に応じて少しずつ同期座標の割合を増やします。
	/// </summary>
	private void UpdateThrowFlightVisual()
	{
		if (!m_ThrowFlight.HasValue) return;
		if (m_PullVisualState.Value.m_Phase != 0 || m_VisualRoot == null || m_VisualRoot.parent != transform)
		{
			// 奪取やキャッチの表示は既に別の処理が担当しています。
			m_ThrowFlight = null;
			return;
		}

		bool shotConfirmed = IsShotInFlight;
		if (!IsSpawned || IsMatchPaused || (HasHolder ? !m_ReleaseVisualPose.HasValue : !shotConfirmed))
		{
			EndThrowFlightVisual();
			return;
		}

		ThrowFlightVisual flight = m_ThrowFlight.Value;
		float elapsed = (float)(Time.timeAsDouble - flight.m_StartedAt);
		Vector3 actual = m_ReleaseVisualPose?.position ?? transform.TransformPoint(VisualDefaultLocalPosition);
		if (shotConfirmed && transform.parent == null)
		{
			ObserveFirstMovement(ref flight, actual, elapsed);
		}

		float blend = UpdateFlightBlend(ref flight, elapsed, shotConfirmed, out float predictionTime, out float delay);
		if (blend >= 1f)
		{
			EndThrowFlightVisual();
			return;
		}

		Vector3 position = m_FlightPrediction.Evaluate(predictionTime, delay, blend, actual);
		// 反射時に一瞬すれ違っただけでは終了せず、連続して本体と重なった時点で引き渡します。
		bool aligned = blend >= 0.5f && shotConfirmed && (position - actual).sqrMagnitude <= m_AlignmentDistanceSquared;
		if (aligned && flight.m_WasAligned)
		{
			EndThrowFlightVisual();
			return;
		}
		flight.m_WasAligned = aligned;
		m_VisualRoot.position = position;
		m_ThrowFlight = flight;
	}

	/// <summary>
	/// 所持中の古い座標を飛翔と誤認しないよう、射出位置を確認するまでは前進だけを検出します。
	/// 確認後は、近くの壁で反射して手前に戻った座標も移動として扱います。
	/// </summary>
	private static void ObserveFirstMovement(ref ThrowFlightVisual flight, Vector3 actual, float elapsed)
	{
		if (flight.m_FirstMovementTime > 0f || flight.m_ReturnStartedAt > 0f) return;

		Vector3 offset = actual - flight.m_Origin;
		if (offset.sqrMagnitude <= m_AlignmentDistanceSquared)
		{
			flight.m_AtOrigin = true;
		}
		else if (flight.m_AtOrigin || Vector3.Dot(offset, flight.m_Direction) > m_AlignmentDistance)
		{
			flight.m_FirstMovementTime = elapsed;
		}
	}

	/// <summary>
	/// 予測軌道を読む時刻と本体に先行する秒数を求め、同期座標を反映する割合を返します。
	/// 本体の移動が届かない場合は、予測を進めずに手元または本体へ戻します。
	/// </summary>
	private static float UpdateFlightBlend(ref ThrowFlightVisual flight, float elapsed, bool shotConfirmed,
		out float predictionTime, out float delay)
	{
		delay = Mathf.Min(flight.m_FirstMovementTime, m_MaxMovementWait);
		if (flight.m_FirstMovementTime > 0f)
		{
			// 待機中に止めていた時間を除き、先行していた位置から移動を再開します。
			float movingTime = elapsed - flight.m_FirstMovementTime;
			predictionTime = movingTime + delay;
			float duration = Mathf.Min(Mathf.Clamp(delay * 4f, m_MinBlendDuration, m_MaxBlendDuration),
				m_MaxPredictionTime - flight.m_FirstMovementTime);
			return duration > 0f ? Mathf.SmoothStep(0f, 1f, movingTime / duration) : 1f;
		}

		predictionTime = Mathf.Min(elapsed, m_MaxMovementWait);
		// 射出が確定している場合だけ、先行位置でさらに150ms待ちます。
		if (flight.m_ReturnStartedAt == 0f)
		{
			float wait = shotConfirmed ? 2f * m_MaxMovementWait : m_MaxMovementWait;
			if (elapsed <= m_MaxMovementWait || elapsed < wait) return 0f;
			flight.m_ReturnStartedAt = wait;
		}
		return Mathf.SmoothStep(0f, 1f, (elapsed - flight.m_ReturnStartedAt) / m_MaxMovementWait);
	}

	/// <summary>
	/// 予測描画を終了し、所持解除の同期待ちなら手離れ位置、それ以外はボール本体に戻します。
	/// </summary>
	private void EndThrowFlightVisual()
	{
		if (!m_ThrowFlight.HasValue) return;
		m_ThrowFlight = null;
		if (m_VisualRoot != null && m_VisualRoot.parent == transform)
		{
			if (m_ReleaseVisualPose.HasValue) ApplyReleaseVisualPose();
			else m_VisualRoot.localPosition = VisualDefaultLocalPosition;
		}
	}
}
