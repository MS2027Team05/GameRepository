// ElectricAction.cs

using System;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 電撃アクションのチャージ・発射・命中処理を管理します。
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public partial class ElectricAction : NetworkBehaviour, IElectricAction
{
	[Header("チャージ設定")]
	[SerializeField] private float m_ChargeDuration = 1.5f;
	[SerializeField] private float m_RequiredCost = 20.0f;
	[Tooltip("チャージしていない間のゲージ減少速度（1秒あたりの割合）")]
	[SerializeField] private float m_ChargeDecaySpeed = 0.25f;

	[Header("電撃設定")]
	[SerializeField] private float m_StunDuration = 2.0f;
	[SerializeField] private float m_MaxHitDistance = 30.0f;

	private ILockOnProvider m_LockOnProvider;
	private IPlayerResource m_PlayerResource;
	private PlayerBallCarrier m_LastHolder;
	private PlayerNetworkProfile m_HolderProfile;

	private float m_ChargeTimer;
	private bool m_IsCharging;


	// チャージ進捗ログの出力間隔
	private float m_NextChargeLogTime;

	// 満タンログを一度だけ出すためのフラグ
	private bool m_LoggedChargeFull;



	public bool IsCharging => m_IsCharging;

	/// <summary>
	/// サーバー側で敵プレイヤーへスタンを適用した際に通知します(攻撃者ClientId, 被弾者ClientId)。
	/// </summary>
	public static event Action<ulong, ulong> OnServerEnemyStunned;

	public float ChargeRatio =>
		m_ChargeDuration <= 0.0f
			? 1.0f
			: Mathf.Clamp01(m_ChargeTimer / m_ChargeDuration);

	public float RequiredCost => m_RequiredCost;

	public bool CanAcquireLockedBall(ETeamType team)
	{
		if (!m_IsCharging || ChargeRatio < 1f || m_PlayerResource == null || !m_PlayerResource.CanAfford(RequiredCost) ||
			m_LockOnProvider == null || !m_LockOnProvider.HasValidTarget) return false;

		var target = m_LockOnProvider.CurrentTargetObject;
		if (target == null || !IsInHitRange(target.transform.position)) return false;
		if (!TutorialScope.CanInteract(gameObject, target)) return false;

		BallController ball = null;
		if (m_LockOnProvider.CurrentTargetType == ELockOnTargetType.Ball)
		{
			ball = target.GetComponentInParent<BallController>();
		}
		else if (m_LockOnProvider.CurrentTargetType == ELockOnTargetType.EnemyPlayer)
		{
			PlayerBallCarrier enemyCarrier = target.GetComponentInParent<PlayerBallCarrier>();
			ball = enemyCarrier != null ? enemyCarrier.HeldBall : null;
		}

		if (ball == null || !ball.IsSpawned || ball.IsStealing) return false;
		if (!TutorialScope.CanInteract(gameObject, ball.gameObject)) return false;

		bool targetsBall = m_LockOnProvider.CurrentTargetType == ELockOnTargetType.Ball && target == ball.gameObject;
		if (!ball.HasHolder) return targetsBall;

		var holder = ball.CurrentHolder;
		if (holder == null || holder.NetworkObjectId == NetworkObjectId) return false;
		if (holder != m_LastHolder)
		{
			m_LastHolder = holder;
			m_HolderProfile = holder.GetComponent<PlayerNetworkProfile>();
		}
		return m_HolderProfile != null && m_HolderProfile.Team != ETeamType.None && m_HolderProfile.Team != team &&
			(targetsBall || (m_LockOnProvider.CurrentTargetType == ELockOnTargetType.EnemyPlayer &&
			team != ETeamType.None && target == holder.gameObject));
	}

	private bool IsInHitRange(Vector3 position) => m_MaxHitDistance >= 0f &&
		(position - transform.position).sqrMagnitude <= m_MaxHitDistance * m_MaxHitDistance;

	private void Awake()
	{
		m_LockOnProvider = GetComponent<ILockOnProvider>();
		m_PlayerResource = GetComponent<IPlayerResource>();
		InitializeAcquisitionAction();
	}

	/// <summary>
	/// 電撃チャージを開始します。
	/// </summary>
	public void BeginCharge()
	{
		if (!IsOwner)
		{
			Debug.LogWarning(
				"[Electric Debug] チャージ開始失敗：Ownerではありません。");
			return;
		}

		if (m_AcquisitionAnimation == null || !m_AcquisitionAnimation.BeginUltraSet()) return;
		m_ElectricRequestVersion++;
		// 進捗はリセットせず、前回の続きから開始
		m_IsCharging = true;

		m_NextChargeLogTime = 0.0f;
		m_LoggedChargeFull = false;

		Debug.Log(
			$"[Electric Debug] チャージ開始。現在の進捗={ChargeRatio * 100.0f:F0}%");
	}

	/// <summary>
	/// 電撃チャージを更新します。
	/// 有効なロックオン対象が存在するときだけチャージを進めます。
	/// </summary>
	public void UpdateCharge(float deltaTime)
	{
		if (!IsOwner)
			return;

		// チャージ中でない場合は徐々に減少
		if (!m_IsCharging)
		{
			m_ChargeTimer -=
				Mathf.Max(0.0f, deltaTime) *
				m_ChargeDecaySpeed *
				m_ChargeDuration;

			m_ChargeTimer = Mathf.Max(0.0f, m_ChargeTimer);

			return;
		}

		m_AcquisitionAnimation?.SetUltraChargeFull(ChargeRatio >= 1f);
		// 有効な対象が存在するか確認
		if (m_LockOnProvider == null ||
			!m_LockOnProvider.HasValidTarget)
		{
			return;
		}

		// 電撃の対象として有効な種類か確認
		ELockOnTargetType targetType =
			m_LockOnProvider.CurrentTargetType;

		if (targetType != ELockOnTargetType.Ball &&
			targetType != ELockOnTargetType.EnemyPlayer)
		{
			return;
		}

		m_ChargeTimer += Mathf.Max(0.0f, deltaTime);

		m_ChargeTimer = Mathf.Min(
			m_ChargeTimer,
			Mathf.Max(0.0f, m_ChargeDuration));

		float currentRatio = ChargeRatio;
		m_AcquisitionAnimation?.SetUltraChargeFull(currentRatio >= 1f);

		// チャージ満タン
		if (currentRatio >= 1.0f)
		{
			if (!m_LoggedChargeFull)
			{
				m_LoggedChargeFull = true;

				Debug.Log(
					"[Electric Debug] チャージ満タン。左クリックを離すと発射します。");
			}

			return;
		}

		// 0.25秒ごとにチャージ進捗を表示
		if (Time.time >= m_NextChargeLogTime)
		{
			m_NextChargeLogTime = Time.time + 0.25f;

			Debug.Log(
				$"[Electric Debug] チャージ中 " +
				$"時間={m_ChargeTimer:F2}/{m_ChargeDuration:F2}秒 " +
				$"進捗={currentRatio * 100.0f:F0}%");
		}
	}

	/// <summary>
	/// チャージをキャンセルします。
	/// </summary>
	public void CancelCharge()
	{
		if (m_IsCharging)
		{
			Debug.Log(
				$"[Electric Debug] チャージキャンセル。 " +
				$"進捗={ChargeRatio * 100.0f:F0}%");
		}

		m_IsCharging = false;
		m_AcquisitionAnimation?.CancelAcquisitionCharge();

		m_NextChargeLogTime = 0.0f;
		m_LoggedChargeFull = false;
	}

	/// <summary>
	/// チャージ状態および蓄積されたチャージ進捗を0へ初期化します。
	/// </summary>
	public void ResetCharge()
	{
		CancelPendingElectricAction();
		CancelCharge();
		m_ChargeTimer = 0.0f;
	}

	/// <summary>
	/// チャージ完了後、ロックオン対象へ電撃を発射します。
	/// </summary>
	public bool TryReleaseAndFire()
	{
		Debug.Log(
			$"[Electric Debug] 発射判定開始 " +
			$"IsOwner={IsOwner}, " +
			$"IsCharging={m_IsCharging}, " +
			$"ChargeRatio={ChargeRatio:F2}");

		if (!IsOwner)
		{
			Debug.LogWarning(
				"[Electric Debug] Ownerではないため発射できません。");
			return false;
		}

		if (!m_IsCharging)
		{
			Debug.LogWarning(
				"[Electric Debug] チャージ状態ではありません。");
			return false;
		}

		// チャージが完了していなければ発射しない
		if (ChargeRatio < 1.0f)
		{
			Debug.LogWarning(
				$"[Electric Debug] チャージ不足です。現在の割合={ChargeRatio:F2}");

			CancelCharge();
			return false;
		}

		if (m_LockOnProvider == null)
		{
			Debug.LogError(
				"[Electric Debug] LockOnProviderが取得できていません。");

			CancelCharge();
			return false;
		}

		if (!m_LockOnProvider.HasValidTarget)
		{
			Debug.LogWarning(
				"[Electric Debug] 有効なロックオン対象がありません。");

			CancelCharge();
			return false;
		}

		ELockOnTargetType targetType =
			m_LockOnProvider.CurrentTargetType;

		GameObject target =
			m_LockOnProvider.CurrentTargetObject;

		Debug.Log(
			$"[Electric Debug] 対象確認 " +
			$"TargetType={targetType}, " +
			$"Target={(target != null ? target.name : "NULL")}");

		if (target == null ||
			(targetType != ELockOnTargetType.Ball &&
			 targetType != ELockOnTargetType.EnemyPlayer))
		{
			Debug.LogWarning(
				"[Electric Debug] 対象がボールまたは敵プレイヤーではありません。");

			CancelCharge();
			return false;
		}

		NetworkObject targetNetworkObject =
			FindTargetNetworkObject(target, targetType);

		if (targetNetworkObject == null)
		{
			Debug.LogWarning(
				"[Electric Debug] 対象のNetworkObjectを取得できません。");

			CancelCharge();
			return false;
		}

		if (!targetNetworkObject.IsSpawned)
		{
			Debug.LogWarning(
				"[Electric Debug] 対象のNetworkObjectがSpawnされていません。");

			CancelCharge();
			return false;
		}

		ulong targetId =
			targetNetworkObject.NetworkObjectId;

		// 発射条件を満たした場合だけShotを開始し、完了後の電撃を予約します。
		if (!QueueElectricAfterShot(targetId, targetType))
		{
			CancelCharge();
			return false;
		}

		// 発射成功時はチャージ進捗をリセット
		m_IsCharging = false;
		m_ChargeTimer = 0.0f;

		Debug.Log(
			$"[Electric Debug] Shot開始。完了後の発射を予約 TargetId={targetId}");

		return true;
	}

	/// <summary>
	/// 対象のNetworkObjectを取得します。
	/// </summary>
	private NetworkObject FindTargetNetworkObject(
		GameObject target,
		ELockOnTargetType targetType)
	{
		if (targetType == ELockOnTargetType.Ball)
		{
			BallController ball =
				target.GetComponentInParent<BallController>();

			return ball != null
				? ball.NetworkObject
				: null;
		}

		if (targetType == ELockOnTargetType.EnemyPlayer)
		{
			IStunnable stunnable =
				target.GetComponentInParent<IStunnable>();

			if (stunnable is Component stunnableComponent)
			{
				return stunnableComponent.GetComponent<NetworkObject>();
			}

			return null;
		}

		return null;
	}


	/// <summary>
	/// Host側で電撃命中処理を実行します。
	/// </summary>
	private void ApplyElectricHitServer(
		ulong targetNetworkObjectId,
		ELockOnTargetType targetType)
	{
		if (!IsServer)
			return;

		if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(
			targetNetworkObjectId,
			out NetworkObject targetNetworkObject))
		{
			return;
		}

		// 対象までの距離とスコープをサーバー側でも確認
		if (!IsInHitRange(targetNetworkObject.transform.position))
			return;

		if (!TutorialScope.CanInteract(gameObject, targetNetworkObject.gameObject))
			return;

		PlayerBallCarrier attackerCarrier =
			GetComponent<PlayerBallCarrier>();

		PlayerNetworkProfile attackerProfile =
			GetComponent<PlayerNetworkProfile>();

		if (attackerCarrier == null || attackerProfile == null)
			return;

		// 攻撃側がすでにボールを持っている場合は奪取できません。
		if (attackerCarrier.HasBall)
			return;


		// ボールに命中した場合
		if (targetType == ELockOnTargetType.Ball)
		{
			BallController ball =
				targetNetworkObject.GetComponent<BallController>();

			if (ball == null)
				return;

			// 誰も所持していないボールの場合
			// スタン処理は行わず、そのまま引き寄せます。
			if (!ball.HasHolder)
			{
				Debug.Log(
					"[Electric Debug] 未所持ボールに電撃が命中。引き寄せを開始します。");

				bool pullStarted = ball.TryStealHolder(
					OwnerClientId,
					NetworkObjectId);

				if (!pullStarted)
				{
					Debug.Log(
						"[Electric Debug] 未所持ボールの引き寄せに失敗しました。");
				}

				return;
			}

			// 現在の所持者をNetworkObjectIdで取得
			NetworkObject previousHolder =
				FindNetworkObjectById(ball.CurrentHolderNetworkObjectId);

			if (previousHolder == null)
				return;

			PlayerNetworkProfile previousProfile =
				previousHolder.GetComponent<PlayerNetworkProfile>();

			// 敵チームのボールだけ奪取可能
			if (previousProfile == null ||
				previousProfile.Team == ETeamType.None ||
				previousProfile.Team == attackerProfile.Team)
			{
				return;
			}

			Debug.Log(
				"[Electric Debug] ボールに電撃が命中。奪取処理を開始します。");

			TryStealAndStun(ball, previousHolder, previousHolder.GetComponent<IStunnable>());

			return;
		}

		// 敵プレイヤーまたは敵NPCに命中した場合
		if (targetType == ELockOnTargetType.EnemyPlayer)
		{
			if (targetNetworkObject.NetworkObjectId == NetworkObjectId)
				return;

			IStunnable enemyStunnable =
				targetNetworkObject.GetComponent<IStunnable>();

			if (enemyStunnable == null)
				return;

			PlayerNetworkProfile enemyProfile =
				targetNetworkObject.GetComponent<PlayerNetworkProfile>();

			if (enemyProfile == null ||
				enemyProfile.Team == ETeamType.None ||
				attackerProfile.Team == ETeamType.None)
			{
				return;
			}

			// 味方には電撃を当てない
			if (attackerProfile.Team == enemyProfile.Team)
			{
				Debug.Log(
					"[Electric Debug] 味方への電撃を無効化しました。");
				return;
			}

			PlayerBallCarrier enemyCarrier =
				targetNetworkObject.GetComponent<PlayerBallCarrier>();

			if (enemyCarrier == null || !enemyCarrier.HasBall)
			{
				Debug.Log(
					"[Electric Debug] 敵はボールを所持していません。スタンしません。");
				return;
			}

			BallController heldBall = enemyCarrier.HeldBall;
			if (heldBall != null &&
				heldBall.IsSpawned &&
				heldBall.HasHolder &&
				heldBall.CurrentHolderNetworkObjectId == targetNetworkObject.NetworkObjectId &&
				TutorialScope.CanInteract(gameObject, heldBall.gameObject))
			{
				Debug.Log(
					"[Electric Debug] 敵に電撃が命中。ボール奪取を試みます。");

				TryStealAndStun(heldBall, targetNetworkObject, enemyStunnable);
				return;
			}

			// 保持参照が未解決の場合のみシーン内からフォールバック検索
			BallController[] balls =
				FindObjectsByType<BallController>(
					FindObjectsSortMode.None);

			foreach (BallController ball in balls)
			{
				if (ball == null || !ball.HasHolder)
					continue;

				if (ball.CurrentHolderNetworkObjectId != targetNetworkObject.NetworkObjectId)
					continue;

				if (!TutorialScope.CanInteract(gameObject, ball.gameObject))
					continue;

				Debug.Log(
					"[Electric Debug] 敵に電撃が命中。ボール奪取を試みます。");

				TryStealAndStun(ball, targetNetworkObject, enemyStunnable);

				break;
			}
		}
	}

	/// <summary>
	/// 指定されたNetworkObjectIdのNetworkObjectを検索します。
	/// </summary>
	private NetworkObject FindNetworkObjectById(ulong networkObjectId)
	{
		if (NetworkManager.Singleton == null ||
			NetworkManager.Singleton.SpawnManager == null)
		{
			return null;
		}

		NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(
			networkObjectId,
			out NetworkObject networkObject);

		return networkObject;
	}

	/// <summary>
	/// 奪取によって元の所持者からボールが離れた直後にスタンを適用します。
	/// </summary>
	private void TryStealAndStun(
		BallController ball,
		NetworkObject previousHolder,
		IStunnable previousStunnable)
	{
		if (!IsServer ||
			ball == null ||
			previousHolder == null ||
			!previousHolder.IsSpawned ||
			!ball.HasHolder ||
			ball.CurrentHolderNetworkObjectId != previousHolder.NetworkObjectId ||
			ball.IsStealing)
		{
			return;
		}

		// 奪取開始
		bool stealStarted = ball.TryStealHolder(
			OwnerClientId,
			NetworkObjectId);

		if (!stealStarted)
		{
			Debug.Log(
				"[Electric Debug] ボール奪取に失敗しました。スタンしません。");
			return;
		}

		// TryStealHolderの成功時点で、元の所持者からの切り離しと所持解除は完了しています。
		// 攻撃者の手元への到着は待たず、通常の投球・パスの解放処理とは分離します。
		if (previousHolder == null ||
			!previousHolder.IsSpawned)
		{
			return;
		}

		previousStunnable?.ApplyTimedStunServer(m_StunDuration, NetworkManager.ServerTime.Time);

		if (previousHolder.IsPlayerObject)
		{
			OnServerEnemyStunned?.Invoke(
				OwnerClientId,
				previousHolder.OwnerClientId);
		}

		Debug.Log(
			$"[Electric Debug] 奪取によるボール切り離し成功。敵にスタンを要求しました。Duration={m_StunDuration}");
	}
}
