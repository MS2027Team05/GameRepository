using UnityEngine;

/// <summary>
/// 地上・曲面・壁面でのカメラ基準歩行移動・運動量転送・ダウンフォース・姿勢回転を担当するコンポーネント。
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public partial class PlayerSurfaceMover : MonoBehaviour, ISurfaceMover
{
	private const float m_SteepBlendStartDot = 0.85f;
	private const float m_SteepBlendEndDot = 0.98f;

	[Header("地上移動パラメータ")]
	// 想定設定値: 10.0f (地上歩行移動速度)
	[SerializeField] private float m_GroundMoveSpeed;

	[Tooltip("地上の特殊移動構え中の移動速度(m/s)。0なら通常の地上移動速度を使います。")]
	[Min(0f)]
	[SerializeField] private float m_GroundAimMoveSpeed;

	[Tooltip("地上のボール奪い構え中の移動速度(m/s)。0なら通常の地上移動速度を使います。")]
	[Min(0f)]
	[SerializeField] private float m_GroundAcquisitionAimMoveSpeed;

	// 想定設定値: 15.0f (地上加減速のレスポンス)
	[SerializeField] private float m_GroundAcceleration;

	// 想定設定値: 15.0f (曲面接地を維持する下向きの吸着力)
	[SerializeField] private float m_GroundStickForce;

	// 想定設定値: 10.0f (歩行中の曲面法線への姿勢追従速度)
	[SerializeField] private float m_SurfaceAlignSpeed;

	[Header("デバッグ表示設定")]
	// 想定設定値: true
	[SerializeField] private bool m_EnableDebugDraw;

	private Rigidbody m_Rigidbody;
	private IGroundDetector m_GroundDetector;
	private ICameraEffect m_CameraEffect;
	private IPlayerFacingSource m_FacingSource;
	private PlayerAnimationController m_AnimationController;
	private Vector2 m_MoveInput;
	private Transform m_CameraTransform;
	private float m_SpeedMultiplier = 1.0f;
	private Vector3 m_LastMoveDirection = Vector3.forward;
	private float m_LastPlaneSpeed;
	private Vector3 m_LastSnapVelocity;
	private Vector3 m_LastDownforce;
	private float m_LastNormalDiff;
	private Vector3 m_PreviousGroundNormal;
	private bool m_HasPreviousGroundNormal;

	/// <summary>
	/// 現在の接平面進行方向ベクトルを取得します。
	/// </summary>
	public Vector3 CurrentMoveDirection { get => m_LastMoveDirection; }

	/// <summary>
	/// 現在の接平面走破速度の絶対値を取得します。
	/// </summary>
	public float CurrentPlaneSpeed { get => m_LastPlaneSpeed; }

	/// <summary>
	/// 診断・検証用: 直近フレームで適用されたスナップ速度を取得します。
	/// </summary>
	public Vector3 LastSnapVelocity { get => m_LastSnapVelocity; }

	/// <summary>
	/// 診断・検証用: 直近フレームで適用されたダウンフォースを取得します。
	/// </summary>
	public Vector3 LastDownforce { get => m_LastDownforce; }

	/// <summary>
	/// 診断・検証用: 直近フレームの法線角度差(0:平坦〜1:直角)を取得します。
	/// </summary>
	public float LastNormalDiff { get => m_LastNormalDiff; }

	/// <summary>
	/// 診断・検証用: 直近フレームの入力ベクトル(WASD)を取得します。
	/// </summary>
	public Vector2 CurrentMoveInput { get => m_MoveInput; }

	private void Awake()
	{
		m_Rigidbody = GetComponent<Rigidbody>();
		m_GroundDetector = GetComponent<IGroundDetector>();
		m_CameraEffect = GetComponent<ICameraEffect>();
		m_FacingSource = GetComponent<IPlayerFacingSource>();
		m_AnimationController = GetComponent<PlayerAnimationController>();
	}

	/// <summary>
	/// 地上移動用の入力ベクトルと基準となるカメラのTransformを設定します。
	/// </summary>
	/// <param name="moveInput">入力ベクトル(WASD/スティック)</param>
	/// <param name="cameraTransform">視点基準となるカメラのTransform</param>
	public void SetMoveInput(Vector2 moveInput, Transform cameraTransform)
	{
		m_MoveInput = moveInput;
		m_CameraTransform = cameraTransform;
	}

	/// <summary>
	/// 移動速度の倍率を設定します(ボール所持時のデバフ等)。
	/// </summary>
	/// <param name="multiplier">速度倍率(通常時は1.0f、所持時は0.7f等)</param>
	public void SetSpeedMultiplier(float multiplier)
	{
		m_SpeedMultiplier = multiplier;
	}

	/// <summary>
	/// 復帰時に入力・歩行速度・運動量の履歴を初期化します。
	/// </summary>
	public void ResetMovement()
	{
		CancelLandingMomentum();
		m_MoveInput = Vector2.zero;
		m_CameraTransform = null;
		m_LastMoveDirection = transform.forward;
		m_LastPlaneSpeed = 0f;
		m_LastSnapVelocity = Vector3.zero;
		m_LastDownforce = Vector3.zero;
		m_LastNormalDiff = 0f;
		m_HasPreviousGroundNormal = false;
	}

	/// <summary>
	/// 地上・曲面移動および姿勢回転をFixedUpdateタイミングで更新します。
	/// </summary>
	public void UpdateSurfaceMovement()
	{
		if (m_Rigidbody == null || m_Rigidbody.isKinematic)
		{
			return;
		}

		bool isGrounded = m_GroundDetector != null && m_GroundDetector.IsGrounded;
		Vector3 groundNormal = m_GroundDetector != null ? m_GroundDetector.CurrentGroundNormal : Vector3.up;
		float groundGap = m_GroundDetector != null ? m_GroundDetector.GroundGap : 0f;

		if (!isGrounded)
		{
			CancelLandingMomentum();
			m_LastPlaneSpeed = 0f;
			m_HasPreviousGroundNormal = false;
			// 未接地かつ非落下時: 直前の歩行慣性で空中滑走しないようドラッグ制動
			float dragRate = m_GroundAcceleration > 0f ? m_GroundAcceleration * 2.5f : 30.0f;
			m_Rigidbody.linearVelocity = Vector3.MoveTowards(m_Rigidbody.linearVelocity, Vector3.zero, dragRate * Time.fixedDeltaTime);
			return;
		}

		Vector3 targetVelocity = Vector3.zero;
		Vector3 moveDir = Vector3.zero;
		Vector3 requestedMoveDirection = Vector3.zero;
		float moveSpeed = m_GroundMoveSpeed > 0f ? m_GroundMoveSpeed : 10.0f;
		if (m_GroundAcquisitionAimMoveSpeed > 0f && m_AnimationController != null &&
			m_AnimationController.IsAcquisitionAiming && !m_AnimationController.IsAirAcquisition)
		{
			moveSpeed = m_GroundAcquisitionAimMoveSpeed;
		}
		else if (m_GroundAimMoveSpeed > 0f && m_AnimationController != null && m_AnimationController.IsGroundSpecialMoveAiming)
		{
			moveSpeed = m_GroundAimMoveSpeed;
		}
		float targetSpeed = moveSpeed * m_SpeedMultiplier;

		if (m_MoveInput.sqrMagnitude > 0.001f && TryResolveMovementBasis(groundNormal, out Vector3 forwardOnPlane, out Vector3 rightOnPlane))
		{
			Vector3 rawMoveDir = forwardOnPlane * m_MoveInput.y + rightOnPlane * m_MoveInput.x;
			if (rawMoveDir.sqrMagnitude > 0.0001f)
			{
				rawMoveDir.Normalize();
			}
			requestedMoveDirection = rawMoveDir;

			// 【アルゴリズム: 接平面移動ベクトルの慣性平滑化 (Tangent Plane Inertial Smoothing)】
			// 角を回り込む際、法線の回転に伴ってカメラの投影ベクトルが直角にねじれてガタつくのを防止します。
			// 直前の進行方向 m_LastMoveDirection を現在の新法線接平面上に再投影(ProjectOnPlane)して基準を保ち、
			// 接地法線 groundNormal を回転軸とした接平面上の角度補間を行うことで180度反転時の軸ブレも排除します。
			if (m_LastMoveDirection.sqrMagnitude > 0.001f && rawMoveDir.sqrMagnitude > 0.001f)
			{
				Vector3 lastOnPlane = Vector3.ProjectOnPlane(m_LastMoveDirection, groundNormal);
				if (lastOnPlane.sqrMagnitude > 0.001f)
				{
					lastOnPlane.Normalize();

					// 平坦地では素早いレスポンス(40.0f)、角回り込み過渡期は滑らかな円弧補間(18.0f)を適用
					float turnRate = m_LastNormalDiff > 0.05f ? 18.0f : 40.0f;
					float t = Mathf.Clamp01(turnRate * Time.fixedDeltaTime);
					float signedAngle = Vector3.SignedAngle(lastOnPlane, rawMoveDir, groundNormal);
					if (Mathf.Abs(signedAngle) > 179.0f)
					{
						// 前後逆入力など180度切り返し時に回転方向が左右へチャタリングしないよう符号を固定
						signedAngle = 180.0f;
					}

					moveDir = (Quaternion.AngleAxis(signedAngle * t, groundNormal) * lastOnPlane).normalized;
				}
				else
				{
					moveDir = rawMoveDir;
				}
			}
			else
			{
				moveDir = rawMoveDir;
			}

			if (moveDir.sqrMagnitude > 0.001f)
			{
				m_LastMoveDirection = moveDir;
			}

			targetVelocity = moveDir * targetSpeed;
		}

		// 姿勢回転: ロール(斜めの傾き)のない垂直90度姿勢を適用
		ApplyGroundRotation(moveDir, groundNormal);

		// 移動床(往復ブロック等)の速度を取得
		Vector3 groundVelocity = m_GroundDetector != null ? m_GroundDetector.GroundVelocity : Vector3.zero;

		// 現在のRigidbody速度から移動床速度を差し引いた相対速度を接平面成分と法線成分に分解
		Vector3 relativeVel = m_Rigidbody.linearVelocity - groundVelocity;
		Vector3 normalVel = Vector3.Project(relativeVel, groundNormal);
		Vector3 planeVel = relativeVel - normalVel;
		// 前回分の追加慣性を分離し、通常の加減速へ累積させないようにします。
		planeVel -= Vector3.ProjectOnPlane(m_AppliedLandingMomentum, groundNormal);

		// 接地面が変わったときだけ直前の速度を引き継ぎ、通常の加速では最高速度へ補正しません。
		bool groundNormalChanged = m_HasPreviousGroundNormal &&
			Vector3.Dot(m_PreviousGroundNormal, groundNormal) < 0.9999f;
		if (groundNormalChanged && m_MoveInput.sqrMagnitude > 0.001f && moveDir.sqrMagnitude > 0.001f)
		{
			float preservedSpeed = Mathf.Min(m_LastPlaneSpeed, targetSpeed);
			float currentForwardSpeed = Vector3.Dot(planeVel, moveDir);

			if (currentForwardSpeed < preservedSpeed * 0.85f && m_LastPlaneSpeed > targetSpeed * 0.5f)
			{
				planeVel = moveDir * preservedSpeed;
			}
		}
		m_PreviousGroundNormal = groundNormal;
		m_HasPreviousGroundNormal = true;

		// 接平面上の速度を加減速補間
		float accel = m_GroundAcceleration > 0f ? m_GroundAcceleration : 15.0f;
		Vector3 newPlaneVel = Vector3.MoveTowards(planeVel, targetVelocity, accel * Time.fixedDeltaTime);
		newPlaneVel += UpdateLandingMomentum(groundNormal, requestedMoveDirection);
		m_LastPlaneSpeed = newPlaneVel.magnitude;

		// 曲面・角回り込み時の求心吸着スナップ
		// 速度に連動した適度な向心力を持たせつつ、急激な階段状付与を抑えて滑らかな円弧軌道を描く
		float currentSpeed = newPlaneVel.magnitude;
		float normalDiff = 1.0f - Mathf.Clamp01(Vector3.Dot(transform.up, groundNormal)); // 0(平坦)〜1(直角)
		m_LastNormalDiff = normalDiff;
		float maxSnapSpeed = Mathf.Max(15.0f, currentSpeed * 1.5f);

		float snapRate = 22.0f;
		float snapSpeed = Mathf.Clamp(groundGap * snapRate, -2.5f, maxSnapSpeed);

		// 角を跨ぐ過渡期(浮き上がり防止)は、法線差に応じて緩やかに向心引き込みをアシスト
		// 低速移動時でも角から空中に抜け出さないよう、法線差に応じた最低限のベース向心吸着力を保証
		if (normalDiff > 0.05f)
		{
			float baseCentripetal = normalDiff * 4.5f;
			// 二乗イージングにより、高速時は速度連動で引き込みを強化
			float smoothCentripetal = Mathf.Max(baseCentripetal, currentSpeed * (normalDiff * normalDiff) * 0.5f);
			snapSpeed = Mathf.Max(snapSpeed, smoothCentripetal);
		}

		Vector3 snapVelocity = -groundNormal * snapSpeed;
		m_LastSnapVelocity = snapVelocity;

		// 地面への安定吸着力(ダウンフォース)
		float stickForce = m_GroundStickForce > 0f ? m_GroundStickForce : 15.0f;
		Vector3 downforce = -groundNormal * stickForce;
		m_LastDownforce = downforce;

		m_Rigidbody.linearVelocity = newPlaneVel + groundVelocity + snapVelocity + downforce * Time.fixedDeltaTime;
	}

	/// <summary>
	/// カメラモジュールまたは基準Transformから、上下角の反転・消失を含まない接平面上の前方・右方基底を取得します。
	/// </summary>
	private bool TryResolveMovementBasis(Vector3 groundNormal, out Vector3 forwardOnPlane, out Vector3 rightOnPlane)
	{
		forwardOnPlane = Vector3.zero;
		rightOnPlane = Vector3.zero;

		if (groundNormal.sqrMagnitude < 0.0001f)
		{
			return false;
		}

		// 通常プレイ時はICameraEffectからPitch非依存の移動基底を取得(自動テストハーネス等でtransformが渡された場合は除く)
		if (m_CameraTransform != transform &&
			m_CameraEffect != null &&
			m_CameraEffect.TryGetMovementBasis(groundNormal, out forwardOnPlane, out rightOnPlane))
		{
			return true;
		}

		if (m_CameraTransform == null)
		{
			return false;
		}

		Vector3 normal = groundNormal.normalized;
		Vector3 camForward = m_CameraTransform.forward;
		Vector3 camUp = m_CameraTransform.up;
		Vector3 camRight = m_CameraTransform.right;

		forwardOnPlane = ComputeBlendedForwardOnPlane(camForward, camUp, normal);
		if (forwardOnPlane.sqrMagnitude < 0.0001f)
		{
			forwardOnPlane = Vector3.ProjectOnPlane(m_LastMoveDirection, normal);
		}

		if (forwardOnPlane.sqrMagnitude < 0.0001f)
		{
			return false;
		}

		forwardOnPlane.Normalize();

		rightOnPlane = Vector3.ProjectOnPlane(camRight, normal);
		if (rightOnPlane.sqrMagnitude < 0.01f)
		{
			float upSign = Vector3.Dot(camUp, normal) < 0.0f ? -1.0f : 1.0f;
			rightOnPlane = Vector3.Cross(normal, forwardOnPlane) * upSign;
		}

		if (rightOnPlane.sqrMagnitude < 0.0001f)
		{
			return false;
		}

		rightOnPlane.Normalize();
		return true;
	}

	/// <summary>
	/// 視線ベクトルと法線が平行に近づく特異点領域において、上下軸の平面投影へ連続ブレンドした前方ベクトルを返します。
	/// </summary>
	private static Vector3 ComputeBlendedForwardOnPlane(Vector3 lookForward, Vector3 lookUp, Vector3 planeNormal)
	{
		float normalDot = Vector3.Dot(lookForward, planeNormal);
		float absDot = Mathf.Abs(normalDot);

		Vector3 forwardFromLook = Vector3.ProjectOnPlane(lookForward, planeNormal);
		Vector3 upReference = normalDot <= 0.0f ? lookUp : -lookUp;
		Vector3 forwardFromUp = Vector3.ProjectOnPlane(upReference, planeNormal);

		float blendWeight = Mathf.InverseLerp(m_SteepBlendStartDot, m_SteepBlendEndDot, absDot);
		if (blendWeight <= 0.0f && forwardFromLook.sqrMagnitude > 0.0001f)
		{
			return forwardFromLook.normalized;
		}

		if (forwardFromUp.sqrMagnitude < 0.0001f)
		{
			return forwardFromLook.sqrMagnitude > 0.0001f ? forwardFromLook.normalized : Vector3.zero;
		}

		Vector3 normalizedUpProj = forwardFromUp.normalized;
		if (blendWeight >= 1.0f || forwardFromLook.sqrMagnitude <= 0.0001f)
		{
			return normalizedUpProj;
		}

		Vector3 normalizedLookProj = forwardFromLook.normalized;
		float signedAngle = Vector3.SignedAngle(normalizedLookProj, normalizedUpProj, planeNormal);
		if (Mathf.Abs(signedAngle) > 179.0f)
		{
			signedAngle = 180.0f;
		}

		return (Quaternion.AngleAxis(signedAngle * blendWeight, planeNormal) * normalizedLookProj).normalized;
	}

	private void ApplyGroundRotation(Vector3 moveDir, Vector3 groundNormal)
	{
		if (m_FacingSource != null && m_FacingSource.TryGetFacingRotation(out Quaternion facingRotation))
		{
			// 歩行の速度・方向を保ち、接地面上で体の正面だけを照準へ合わせます。
			Vector3 aimForward = Vector3.ProjectOnPlane(facingRotation * Vector3.forward, groundNormal);
			if (aimForward.sqrMagnitude < 0.001f)
			{
				// 真上・真下を狙う場合は、直前の正面方向を接地面に沿って維持します。
				aimForward = Vector3.ProjectOnPlane(transform.forward, groundNormal);
			}
			if (aimForward.sqrMagnitude > 0.0001f && groundNormal.sqrMagnitude > 0.0001f)
			{
				m_Rigidbody.MoveRotation(Quaternion.LookRotation(aimForward.normalized, groundNormal));
			}
			return;
		}
		Vector3 targetForward;

		if (moveDir.sqrMagnitude > 0.001f)
		{
			targetForward = moveDir;
		}
		else
		{
			targetForward = Vector3.ProjectOnPlane(transform.forward, groundNormal);
			if (targetForward.sqrMagnitude < 0.001f)
			{
				targetForward = Vector3.ProjectOnPlane(-transform.up, groundNormal);
			}
		}

		if (targetForward.sqrMagnitude > 0.0001f && groundNormal.sqrMagnitude > 0.0001f)
		{
			targetForward.Normalize();
			Quaternion targetRotation = Quaternion.LookRotation(targetForward, groundNormal);
			float baseAlignSpeed = m_SurfaceAlignSpeed > 0f ? m_SurfaceAlignSpeed : 10.0f;

			// 角回り込み時でも急変させず、心地よい円弧を描く範囲(最大16.0f程度)で滑らかに姿勢追従
			float normalDiff = 1.0f - Mathf.Clamp01(Vector3.Dot(transform.up, groundNormal));
			float alignSpeed = baseAlignSpeed + normalDiff * 6.0f;

			Quaternion newRotation = Quaternion.Slerp(
				m_Rigidbody.rotation,
				targetRotation,
				Mathf.Clamp01(alignSpeed * Time.fixedDeltaTime));
			m_Rigidbody.MoveRotation(newRotation);
		}
	}
}
