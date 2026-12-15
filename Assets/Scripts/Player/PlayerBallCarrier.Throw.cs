using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Clientの通常投球をHostで予約します。手離れまでの時間を射出要求の通信に使い、
/// 所持解除と物理演算は従来どおりHostのBallControllerに任せます。
/// </summary>
public partial class PlayerBallCarrier
{
	private struct ScheduledThrow
	{
		public BallController m_Ball;
		public uint m_Version;
		public double m_ReleaseAt;
		public Vector3 m_Direction;
		public bool m_UseTargetPoint;
		public Vector3 m_TargetPoint;
	}

	private ScheduledThrow m_ScheduledThrow;
	// 所持を失うと予約は消えますが、同じ要求を再取得後に受理しないよう受付番号は残します。
	private uint? m_LastAcceptedThrowVersion;
	private double m_HeldSinceServerTime;
	internal PlayerAnimationController ThrowAnimation => m_AcquisitionAnimation;

	// 投球ごとの番号でアニメーションと照準を対応付けます。別の投球や追尾パスには流用しません。
	private uint m_ThrowAimVersion;
	private Vector3 m_ThrowDirection;
	private Vector3? m_ThrowTarget;

	/// <summary>
	/// 照準座標を指定する場合も、手元に近すぎるときに使う方向が必要です。
	/// 送信前とHostの受信時に同じ条件で確認します。
	/// </summary>
	private static bool IsValidThrowAim(Vector3 direction, bool useTargetPoint, Vector3 targetPoint)
	{
		float directionSquared = direction.sqrMagnitude;
		return float.IsFinite(directionSquared) && directionSquared > 0.000001f &&
			(!useTargetPoint || float.IsFinite(targetPoint.sqrMagnitude));
	}

	/// <summary>
	/// 投球モーションの開始と同時に照準を送ります。
	/// Host本人は通信待ちがないため、従来の手離れ通知で射出します。
	/// </summary>
	internal bool TryScheduleThrow(Vector3 direction, bool useTargetPoint, Vector3 targetPoint)
	{
		if (!IsSpawned || !IsOwner || !HasBall || ThrowNotifyDelay <= 0f) return false;

		uint version = ThrowAnimation.ThrowVersion;
		if (IsServer)
		{
			ShareThrowAimClientRpc(version, direction, useTargetPoint, targetPoint);
			return false;
		}

		// 描画用のServerTimeには補間用の遅れがあります。入力時点のHost時刻を推定して渡します。
		double startedAt = NetworkManager.LocalTime.Time - NetworkManager.NetworkTimeSystem.LocalBufferSec;
		if (startedAt < 0d) return false;
		// 本人はHostからの返信を待たず、自分が送る照準を描画に使えます。
		RememberThrowAim(version, direction, useTargetPoint, targetPoint);
		RequestShootServerRpc(direction, useTargetPoint, targetPoint, startedAt, version);
		return true;
	}

	/// <summary>
	/// 手離れ時刻は同期済みの投球アニメーションから取得し、追加で必要な照準だけを共有します。
	/// Hostは物理座標を直接表示し、投げた本人は既に同じ照準を持っています。
	/// </summary>
	[ClientRpc]
	private void ShareThrowAimClientRpc(uint version, Vector3 direction, bool useTargetPoint, Vector3 targetPoint)
	{
		if (!IsServer && !IsOwner) RememberThrowAim(version, direction, useTargetPoint, targetPoint);
	}

	private void RememberThrowAim(uint version, Vector3 direction, bool useTargetPoint, Vector3 targetPoint)
	{
		m_ThrowAimVersion = version;
		m_ThrowDirection = direction.normalized;
		m_ThrowTarget = useTargetPoint ? targetPoint : null;
	}

	/// <summary>
	/// 再生中の投球と番号が一致する照準を一度だけ描画に渡します。
	/// 手離れ通知と所持解除のどちらが先でも、同じ投球の予測をやり直さないためです。
	/// </summary>
	internal bool TryTakeThrowAim(out Vector3 direction, out Vector3? target)
	{
		direction = m_ThrowDirection;
		target = m_ThrowTarget;
		if (ThrowAnimation == null || ThrowAnimation.ThrowVersion != m_ThrowAimVersion ||
			!ThrowAnimation.IsThrowPlaying || direction.sqrMagnitude <= 0f) return false;

		m_ThrowDirection = default;
		return true;
	}

	private float ThrowNotifyDelay => m_AcquisitionAnimation != null && m_AcquisitionAnimation.AnimationCatalog != null
		? m_AcquisitionAnimation.AnimationCatalog.Get(EPlayerAnimation.ThrowPlay)?.NotifyDelay ?? 0f : 0f;

	internal void SuppressPickupAfterThrow()
	{
		m_LocalPickupSuppressUntil = Time.time + m_LocalPickupSuppressDuration;
	}

	internal void CancelScheduledThrow()
	{
		m_ThrowDirection = default;
		if (IsSpawned && IsOwner && !IsServer && HasBall) CancelScheduledThrowServerRpc(m_ThrowAimVersion);
	}

	[ServerRpc]
	private void CancelScheduledThrowServerRpc(uint version)
	{
		if (m_ScheduledThrow.m_Ball == null || m_ScheduledThrow.m_Version != version) return;
		m_ScheduledThrow = default;
	}

	// 番号がuintの上限から0へ戻る場合も、直前の投球と順序を比較します。
	private static bool IsNewerThrow(uint candidate, uint previous) => unchecked((int)(candidate - previous)) > 0;

	// 予約RPCがアニメーション同期に先着することがあります。
	// 既に次の動作やキャンセルを受信している場合だけ、古い投球として扱います。
	private bool IsThrowSuperseded(uint version) =>
		ThrowAnimation != null && IsNewerThrow(ThrowAnimation.ThrowVersion, version);

	/// <summary>
	/// 手離れまでの長さはHostのカタログから取得します。
	/// 端末間の時計のずれで、モーション開始から手離れまでの時間を超えて待たないようにします。
	/// </summary>
	private void ScheduleThrowServer(BallController ball, Vector3 direction, bool useTargetPoint, Vector3 targetPoint, double startedAt, uint version)
	{
		if (m_ScheduledThrow.m_Ball != null || ball.CurrentHolder != this ||
			startedAt < m_HeldSinceServerTime || IsThrowSuperseded(version)) return;
		if (m_LastAcceptedThrowVersion.HasValue && !IsNewerThrow(version, m_LastAcceptedThrowVersion.Value)) return;

		double now = NetworkManager.ServerTime.Time;
		m_LastAcceptedThrowVersion = version;
		m_ScheduledThrow = new ScheduledThrow
		{
			m_Ball = ball,
			m_Version = version,
			m_ReleaseAt = System.Math.Min(startedAt, now) + ThrowNotifyDelay,
			m_Direction = direction,
			m_UseTargetPoint = useTargetPoint,
			m_TargetPoint = targetPoint
		};
		ShareThrowAimClientRpc(version, direction, useTargetPoint, targetPoint);
	}

	/// <summary>
	/// アニメーションが手の位置を更新した後に、指定時刻を過ぎた予約を一度だけ実行します。
	/// 通信中に手離れ時刻を過ぎた場合も、受信後にもう一度モーションの長さを待ちません。
	/// </summary>
	private void LateUpdate()
	{
		BallController ball = m_ScheduledThrow.m_Ball;
		if (ball == null || !IsSpawned || !IsServer || NetworkManager.ServerTime.Time < m_ScheduledThrow.m_ReleaseAt) return;

		ScheduledThrow request = m_ScheduledThrow;
		m_ScheduledThrow = default;

		if (!ball.IsSpawned || ball.CurrentHolder != this || !HasBall || ball.IsStealing || ball.IsMatchPaused ||
			IsThrowSuperseded(request.m_Version)) return;
		if (m_PlayerController != null && (!m_PlayerController.CanPerformActions || m_PlayerController.IsStunned)) return;
		if (m_AcquisitionAnimation != null && (m_AcquisitionAnimation.IsStunPlaying || m_AcquisitionAnimation.IsRespawning)) return;

		// 予約の時計とリモート再生の時計には差があるため、照準計算と親子解除を同じ手離れ姿勢で行います。
		bool sampled = m_AcquisitionAnimation != null && m_AcquisitionAnimation.TrySampleThrowRelease();
		try
		{
			ShootServer(ball, request.m_Direction, request.m_UseTargetPoint, request.m_TargetPoint);
		}
		finally
		{
			if (sampled) m_AcquisitionAnimation.RestoreThrowPose();
		}
	}
}
