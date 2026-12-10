using Unity.Cinemachine;
using Unity.Netcode;
using UnityEngine;
using DG.Tweening;
using System.Collections.Generic;
using UnityEngine.Rendering;

/// <summary>
/// プレイヤーのカメラ演出および視点回転操作を担当するモジュール。
/// FOV変更やカメラシェイク、着地時の視線維持法線補正および地上・エッジ歩行時の法線追従旋回を管理します。
/// </summary>
public class PlayerCameraEffect : MonoBehaviour, ICameraEffect
{
	private const float m_SteepBlendStartDot = 0.85f;
	private const float m_SteepBlendEndDot = 0.98f;

	[Header("Cinemachine Camera")]
	[SerializeField] private CinemachineCamera m_CinemachineCamera;

	[Header("カメラピボット(未指定時はCinemachineCameraの親オブジェクト)")]
	[SerializeField] private Transform m_CameraPivot;

	[Header("カメラシェイク")]
	[SerializeField] private CinemachineImpulseSource m_ImpulseSource;

	[Header("通常時FOV")]
	[SerializeField] private float m_NormalFOV;

	[Header("高速移動時FOV")]
	[SerializeField] private float m_FallFOV;

	[Header("FOV変更時間")]
	[SerializeField] private float m_FOVChangeDuration;

#pragma warning disable 0414, 0649
	[Header("視点操作感度・角度制限")]
	[SerializeField] private float m_MouseSensitivity;
	[SerializeField] private float m_MinPitchAngle;
	[SerializeField] private float m_MaxPitchAngle;
#pragma warning restore 0414, 0649

	[Header("着地時のカメラ法線追従設定")]
	// 想定設定値: true (true: 着地後に移動または視点入力が入るまで法線追従を待機 / false: 着地直後から法線追従を開始)
	[SerializeField] private bool m_AlignOnlyWhenMoving;
	[Tooltip("垂直着地時に視線維持から法線追従へ逃がし始める実効Pitch角(度)です。0以下ではコード側の代替値(45度)を使用します。")]
	[SerializeField] private float m_LandingSafePitchAngle;

	[Header("接地面法線への姿勢追従速度")]
	[SerializeField] private float m_NormalAlignSpeed;

	[Header("カメラ法線追従の最大角速度(度/秒: 初速スパイク防止)")]
	[SerializeField] private float m_MaxNormalDegreesPerSecond;

	[Header("構え中の移動基底再同期設定")]
	[Tooltip("構え中にスティック入力方向がこの角度(度)以上変化したとき、移動基準を画面基準へ再同期します。0以下ではコード側の代替値(45度)を使用します。")]
	[SerializeField] private float m_MoveBasisRelockAngle;

	[Header("追い越し後のロール正立設定")]
	[Tooltip("頭上・足元追い越し後の地上移動時に適用するロール正立の基本角速度(度/秒)です。0以下ではコード側の代替値(75度/秒)を使用します。")]
	[SerializeField] private float m_RollAlignBaseSpeed;
	[Tooltip("追い越し後のロール正立速度へ加算する視点入力角速度の倍率です。0以下ではコード側の代替値(1.0)を使用します。")]
	[SerializeField] private float m_RollAlignLookSpeedMultiplier;
	[Tooltip("追い越し後のロール正立における最大角速度(度/秒)です。0以下ではコード側の代替値(240度/秒)を使用します。")]
	[SerializeField] private float m_RollAlignMaxSpeed;
	[Tooltip("追い越し後にロール正立を開始する真上・真下からの最小離れ角(度)です。0以下ではコード側の代替値(25度)を使用します。")]
	[SerializeField] private float m_RollAlignStartClearanceAngle;
	[Tooltip("追い越し後のロール正立が最大強度に達する真上・真下からの離れ角(度)です。0以下ではコード側の代替値(55度)を使用します。")]
	[SerializeField] private float m_RollAlignFullClearanceAngle;

	[Header("カメラピボット位置スムース時間(衝撃緩和SmoothDamp)")]
	[SerializeField] private float m_PositionSmoothTime;

	[Header("カメラ障害物回避設定")]
	[SerializeField] private LayerMask m_CameraObstacleLayers;
	[SerializeField] private float m_CameraCollisionRadius = 0.2f;
	[SerializeField] private float m_CameraCollisionOffset = 0.1f;
	[SerializeField] private float m_CameraReturnSpeed = 8f;

	[Header("プレイヤー半透明化設定")]
	[SerializeField] private Transform m_PlayerObject;
	[SerializeField, Range(0.0f, 1.0f)] private float m_PlayerTransparencyAlpha = 0.65f;

	[Header("半透明化を除外するオブジェクト")]
	[SerializeField] private Transform[] m_TransparencyIgnoreObjects;

	[Header("FOV変更")]
	[SerializeField]
	private AnimationCurve m_FOVCurve;

	[Header("視点リセット")]
	// 想定設定値: 0.4f
	[SerializeField] private float m_ViewResetDuration;

	private Coroutine m_FOVCoroutine;
	private PlayerInputReceiver m_InputReceiver;
	private IGroundDetector m_GroundDetector;
	private IGravityMover m_GravityMover;
	private IAimAssist m_AimAssist;
	private NetworkObject m_NetworkObject;
	private PlayerController m_PlayerController;
	private Vector3 m_InitialCameraLocalPosition;
	private Quaternion m_InitialCameraLocalRotation = Quaternion.identity;
	private Vector3 m_PositionVelocity;
	private Vector3 m_CurrentUp = Vector3.up;
	private Quaternion m_CameraRotation = Quaternion.identity;
	private Vector3 m_MoveBasisUp = Vector3.up;
	private Vector3 m_MoveBasisForward = Vector3.forward;
	private Vector3 m_MoveBasisRight = Vector3.right;
	private Vector2 m_LockedMoveInputDir;
	private Vector3 m_LandedSurfaceNormal = Vector3.up;
	private bool m_IsInitialized;
	private bool m_IsMoveBasisDecoupled;
	private bool m_HasLockedMoveInputDir;

	// 着地後の視線維持法線補正フェーズ中かどうか
	private bool m_IsLandingAlignPending;

	// 着地後の法線補正が開始済みかどうか(m_AlignOnlyWhenMoving有効時の入力トリガー管理用)
	private bool m_IsLandingAlignStarted;

	// 直前まで落下(飛行)移動中だったかどうか
	private bool m_WasFalling;

	// 直前まで構え(トリガー/クリック長押し)中だったかどうか
	private bool m_WasAimHolding;

	// 視点リセット中かどうか
	private bool m_IsResettingView;

	// 視点リセット用Tween
	private Sequence m_ViewResetTween;

	// カメラの通常時のローカル位置
	private Vector3 m_DesiredCameraLocalPosition;

	/// <summary>
	/// Rendererごとの元のマテリアルと半透明マテリアルを管理します。
	/// </summary>
	private class PlayerRendererMaterialData
	{
		public Renderer m_Renderer;
		public Material[] m_OriginalMaterials;
		public Material[] m_TransparentMaterials;
	}

	// PlayerのRendererとマテリアルを保存する。
	private readonly List<PlayerRendererMaterialData> m_PlayerMaterialData =
		new List<PlayerRendererMaterialData>();

	// Playerが半透明になっているかどうか。
	private bool m_IsPlayerTransparent;

	private void Awake()
	{
		m_InputReceiver = GetComponent<PlayerInputReceiver>();
		m_GroundDetector = GetComponent<IGroundDetector>();
		m_GravityMover = GetComponent<IGravityMover>();
		m_AimAssist = GetComponent<IAimAssist>();
		m_NetworkObject = GetComponent<NetworkObject>();
		m_PlayerController = GetComponent<PlayerController>();

		if (m_CinemachineCamera != null)
		{
			m_InitialCameraLocalPosition = m_CinemachineCamera.transform.localPosition;
			m_InitialCameraLocalRotation = m_CinemachineCamera.transform.localRotation;
			if (m_CameraPivot == null)
			{
				m_CameraPivot = m_CinemachineCamera.transform.parent;
			}
		}
	}

	private void Start()
	{
		// マルチプレイ環境下では自端末(IsOwner)のみカメラピボットを独立・回転制御
		if (m_NetworkObject != null && !m_NetworkObject.IsOwner)
		{
			return;
		}

		// Playerの元のマテリアルを保存する。
		InitializePlayerMaterials();

		if (m_GravityMover != null)
		{
			m_GravityMover.OnLanded += HandleLanded;
		}

		if (m_CameraPivot != null)
		{
			// 親(Player)の回転に引きずられないよう階層を独立化
			m_CameraPivot.SetParent(null);

			m_CurrentUp = GetCurrentGroundOrTransformUp();

			Vector3 initialForward = Vector3.ProjectOnPlane(transform.forward, m_CurrentUp);
			if (initialForward.sqrMagnitude < 0.001f)
			{
				initialForward = Vector3.ProjectOnPlane(Vector3.forward, m_CurrentUp);
				if (initialForward.sqrMagnitude < 0.001f)
				{
					initialForward = Vector3.Cross(m_CurrentUp, Vector3.right);
				}
			}
			initialForward.Normalize();

			m_CameraRotation = (Quaternion.LookRotation(initialForward, m_CurrentUp) * Quaternion.Euler(12.0f, 0.0f, 0.0f)).normalized;
			SyncMoveBasisToCamera();

			// カメラの通常位置を保存する。
			if (m_CinemachineCamera != null)
			{
				m_DesiredCameraLocalPosition =
					m_CinemachineCamera.transform.localPosition;
			}

			// GameSceneの初期カメラ角度からの補間ずれを防ぐため、生成直後にプレイヤー追従姿勢を即時反映します。
			ApplyCameraPoseImmediate(transform.position, true);
			UpdateCameraCollision();

			m_IsInitialized = true;
		}
	}

	/// <summary>
	/// Playerと子オブジェクトのRendererから元のマテリアルを取得して保存します。
	/// 除外対象に指定されたオブジェクトとその子孫は対象外にします。
	/// </summary>
	private void InitializePlayerMaterials()
	{
		m_PlayerMaterialData.Clear();

		if (m_PlayerObject == null)
		{
			Debug.LogWarning("Player Objectが設定されていません。", this);
			return;
		}

		// Player自身とすべての子オブジェクトからRendererを取得する。
		Renderer[] renderers =
			m_PlayerObject.GetComponentsInChildren<Renderer>(true);

		foreach (Renderer renderer in renderers)
		{
			if (renderer == null)
			{
				continue;
			}

			// 除外対象かどうか確認する。
			bool isIgnored = false;

			foreach (Transform ignoreObject in m_TransparencyIgnoreObjects)
			{
				if (ignoreObject == null)
				{
					continue;
				}

				if (renderer.transform == ignoreObject ||
					renderer.transform.IsChildOf(ignoreObject))
				{
					isIgnored = true;
					break;
				}
			}

			if (isIgnored)
			{
				continue;
			}

			// 現在適用されているマテリアルを保存する。
			Material[] originalMaterials = renderer.sharedMaterials;
			Material[] transparentMaterials =
				new Material[originalMaterials.Length];

			for (int i = 0; i < originalMaterials.Length; i++)
			{
				Material original = originalMaterials[i];

				if (original == null)
				{
					continue;
				}

				// 現在のマテリアルを複製する。
				Material transparent = new Material(original);

				// URP/Litの透明設定に変更する。
				if (transparent.HasProperty("_Surface"))
				{
					transparent.SetFloat("_Surface", 1.0f);
					transparent.SetFloat("_Blend", 0.0f);
					transparent.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
					transparent.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
					transparent.SetFloat("_ZWrite", 0.0f);

					transparent.DisableKeyword("_ALPHATEST_ON");
					transparent.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
					transparent.DisableKeyword("_ALPHAPREMULTIPLY_ON");

					transparent.renderQueue = (int)RenderQueue.Transparent;
				}

				// 元の色を維持したままアルファ値だけ変更する。
				if (transparent.HasProperty("_BaseColor"))
				{
					Color color = transparent.GetColor("_BaseColor");
					color.a = m_PlayerTransparencyAlpha;
					transparent.SetColor("_BaseColor", color);
				}
				else if (transparent.HasProperty("_Color"))
				{
					Color color = transparent.GetColor("_Color");
					color.a = m_PlayerTransparencyAlpha;
					transparent.SetColor("_Color", color);
				}
				else
				{
					Debug.LogWarning(
						$"{original.name} は色のアルファ値を変更できない可能性があります。",
						original);
				}

				transparentMaterials[i] = transparent;
			}

			// Rendererごとに元のマテリアルと半透明マテリアルを保存する。
			PlayerRendererMaterialData data =
				new PlayerRendererMaterialData();

			data.m_Renderer = renderer;
			data.m_OriginalMaterials = originalMaterials;
			data.m_TransparentMaterials = transparentMaterials;

			m_PlayerMaterialData.Add(data);
		}
	}

	/// <summary>
	/// Playerのマテリアルを通常状態・半透明状態へ切り替えます。
	/// </summary>
	/// <param name="isTransparent">半透明にする場合はtrue</param>
	private void SetPlayerTransparency(bool isTransparent)
	{
		if (m_IsPlayerTransparent == isTransparent)
		{
			return;
		}

		m_IsPlayerTransparent = isTransparent;

		foreach (PlayerRendererMaterialData data in m_PlayerMaterialData)
		{
			if (data.m_Renderer == null)
			{
				continue;
			}

			if (isTransparent)
			{
				// 半透明マテリアルへ切り替える。
				data.m_Renderer.sharedMaterials = data.m_TransparentMaterials;
			}
			else
			{
				// 元のマテリアルへ戻す。
				data.m_Renderer.sharedMaterials = data.m_OriginalMaterials;
			}
		}
	}

	private void LateUpdate()
	{
		if (!m_IsInitialized || m_CameraPivot == null)
		{
			return;
		}

		// プレイヤーの位置へ追従: SmoothDampによる滑らかなスプリングダンピングで角の衝撃を吸収
		float smoothTime = m_PositionSmoothTime > 0f ? m_PositionSmoothTime : 0.08f;

		m_CameraPivot.position = Vector3.SmoothDamp(m_CameraPivot.position, transform.position, ref m_PositionVelocity, smoothTime);

		bool isMatchActionEnabled = m_PlayerController == null || m_PlayerController.IsMatchActionEnabled;
		if (!isMatchActionEnabled && !CanControlLookDuringWait())
		{
			return;
		}

		// 視点リセット中でなければ、通常のカメラ制御を行う
		if (!m_IsResettingView)
		{
			if (isMatchActionEnabled)
			{
				UpdateNormalAlignmentForMovement();
			}
			else
			{
				m_WasAimHolding = false;
			}

			// マウス・スティック操作による自由視点回転の更新
			UpdateLookRotation(isMatchActionEnabled);
		}

		// クォータニオン姿勢をピボットへ反映
		m_CameraPivot.rotation = m_CameraRotation;

		// カメラとプレイヤーの間に障害物がある場合はカメラを近づける。
		UpdateCameraCollision();
	}

	private bool CanControlLookDuringWait()
	{
		if (ReplayPlayer.IsReplayActive || OpeningCutscenePlayer.IsCutsceneActive)
		{
			return false;
		}

		if (MatchLoadingOverlayController.Instance != null &&
			MatchLoadingOverlayController.Instance.IsBlockingOverlayActive)
		{
			return false;
		}

		if (MatchManager.Instance == null)
		{
			return true;
		}

		MatchManager.EMatchState state = MatchManager.Instance.MatchState;
		return state == MatchManager.EMatchState.Waiting
			|| state == MatchManager.EMatchState.PreparingRestart
			|| state == MatchManager.EMatchState.Countdown;
	}

	private void UpdateNormalAlignmentForMovement()
	{
		bool isFalling = m_GravityMover != null && m_GravityMover.IsFalling;
		bool isGrounded = m_GroundDetector == null || m_GroundDetector.IsGrounded;
		bool isAimHolding = m_PlayerController != null && m_PlayerController.IsAimHolding;

		if (isFalling)
		{
			// 飛行移動中はカメラの法線追従を行わず視界を安定化
			m_WasFalling = true;
			m_WasAimHolding = false;
			m_IsLandingAlignPending = false;
			m_IsLandingAlignStarted = false;
			SyncMoveBasisToCamera();
			return;
		}

		if (isAimHolding)
		{
			// 構え(長押し)中はカメラを法線へ自動追従させず、移動基準基底のみを管理する
			m_WasAimHolding = true;
			m_IsLandingAlignPending = false;
			m_IsLandingAlignStarted = false;
			if (!m_IsMoveBasisDecoupled)
			{
				SyncMoveBasisToCamera();
				m_IsMoveBasisDecoupled = true;
			}

			if (isGrounded)
			{
				UpdateMoveBasisDuringAim(GetCurrentGroundOrTransformUp());
			}
			else
			{
				m_HasLockedMoveInputDir = false;
			}
			return;
		}

		m_HasLockedMoveInputDir = false;

		if (isGrounded)
		{
			// 空中ブレーキ後などOnLandedを経由せず接地した場合、および構え解除直後は着地補正と同じ流れで追従を開始
			if (m_WasFalling || m_WasAimHolding)
			{
				m_WasAimHolding = false;
				BeginLandingAlign(GetCurrentGroundOrTransformUp());
			}

			UpdateCameraNormalAlignment();

			if (m_IsMoveBasisDecoupled)
			{
				UpdateDecoupledMoveBasisAfterAim();
			}
		}
		else
		{
			m_WasAimHolding = false;
		}
	}

	private void UpdateLookRotation(bool useAimAssist)
	{
		if (m_InputReceiver == null || Cursor.lockState != CursorLockMode.Locked)
		{
			return;
		}

		Vector2 look = m_InputReceiver.LookInput;
		float slowdownMultiplier = 1.0f;
		float assistYawDelta = 0.0f;
		float assistPitchDelta = 0.0f;
		Vector3 yawAxis = GetActiveYawAxis();

		if (useAimAssist)
		{
			m_AimAssist?.EvaluateAimAssist(
				m_CinemachineCamera != null ? m_CinemachineCamera.transform : null,
				yawAxis,
				look,
				m_InputReceiver.MoveInput,
				m_InputReceiver.IsUsingGamepad,
				Time.deltaTime,
				out slowdownMultiplier,
				out assistYawDelta,
				out assistPitchDelta);
		}

		// 水平旋回: 地上正立時は接地面法線、自由回転(空中・構え・傾き)時は実カメラ上軸回りに回転
		float yawAngle = look.x * m_MouseSensitivity * slowdownMultiplier + assistYawDelta;
		Quaternion yawRotation = Quaternion.AngleAxis(yawAngle, yawAxis);

		// 垂直回転: 上下角度のクランプを行わず、カメラローカル右軸回りに頭上・足元を越えて自由回転させる
		float pitchDelta = -look.y * m_MouseSensitivity * slowdownMultiplier + assistPitchDelta;
		Quaternion pitchRotation = Quaternion.AngleAxis(pitchDelta, Vector3.right);

		m_CameraRotation = (yawRotation * m_CameraRotation * pitchRotation).normalized;

		// 構え中にカメラと概ね同一平面上で歩いている場合のみ、移動基底の向きも水平旋回へ連動させる
		if (m_IsMoveBasisDecoupled &&
			m_InputReceiver.MoveInput.sqrMagnitude > 0.001f &&
			Vector3.Dot(m_MoveBasisUp, yawAxis) > 0.7f)
		{
			Vector3 rotatedForward = Vector3.ProjectOnPlane(yawRotation * m_MoveBasisForward, m_MoveBasisUp);
			if (rotatedForward.sqrMagnitude > 0.0001f)
			{
				m_MoveBasisForward = rotatedForward.normalized;
				Vector3 rotatedRight = Vector3.ProjectOnPlane(yawRotation * m_MoveBasisRight, m_MoveBasisUp);
				rotatedRight = Vector3.ProjectOnPlane(rotatedRight, m_MoveBasisForward);
				m_MoveBasisRight = rotatedRight.sqrMagnitude > 0.0001f
					? rotatedRight.normalized
					: Vector3.Cross(m_MoveBasisUp, m_MoveBasisForward).normalized;
			}
		}
	}

	/// <summary>
	/// プレイヤーとカメラの間にある障害物を判定し、カメラの位置を補正する。
	/// </summary>
	private void UpdateCameraCollision()
	{
		if (m_CameraPivot == null || m_CinemachineCamera == null)
		{
			return;
		}

		Transform cameraTransform = m_CinemachineCamera.transform;

		// 通常時のカメラ位置をワールド座標へ変換する。
		Vector3 desiredWorldPosition =
			m_CameraPivot.TransformPoint(m_DesiredCameraLocalPosition);

		// ピボットからカメラまでの方向と距離を取得する。
		Vector3 direction =
			desiredWorldPosition - m_CameraPivot.position;

		float distance = direction.magnitude;

		if (distance <= 0.001f)
		{
			return;
		}

		direction.Normalize();

		// プレイヤーとカメラの間にSphereCastを飛ばす。
		if (Physics.SphereCast(
			m_CameraPivot.position,
			m_CameraCollisionRadius,
			direction,
			out RaycastHit hit,
			distance,
			m_CameraObstacleLayers,
			QueryTriggerInteraction.Ignore))
		{
			// 障害物がある場合はPlayerを半透明にする。
			SetPlayerTransparency(true);

			// 障害物の手前までカメラを移動させる。
			float safeDistance =
				Mathf.Max(0f, hit.distance - m_CameraCollisionOffset);

			Vector3 targetWorldPosition =
				m_CameraPivot.position + direction * safeDistance;

			// カメラのローカル位置へ変換する。
			Vector3 targetLocalPosition =
				m_CameraPivot.InverseTransformPoint(targetWorldPosition);

			// 障害物がある場合は素早くカメラを近づける。
			cameraTransform.localPosition = targetLocalPosition;
		}
		else
		{
			// 障害物がなくなったらPlayerを通常表示に戻す。
			SetPlayerTransparency(false);

			// 障害物がなくなったら通常位置へ滑らかに戻す。
			float returnRate =
				1.0f - Mathf.Exp(-m_CameraReturnSpeed * Time.deltaTime);

			cameraTransform.localPosition = Vector3.Lerp(
				cameraTransform.localPosition,
				m_DesiredCameraLocalPosition,
				returnRate);
		}
	}

	/// <summary>
	/// 指定された接地法線に対して、上下角の特異点や反転を含まない移動用の前方・右方単位ベクトルを取得します。
	/// </summary>
	/// <param name="groundNormal">現在の接地法線ベクトル</param>
	/// <param name="forwardOnPlane">接平面上の前方単位ベクトル</param>
	/// <param name="rightOnPlane">接平面上の右方単位ベクトル</param>
	/// <returns>有効な移動基底を算出できた場合はtrue</returns>
	public bool TryGetMovementBasis(Vector3 groundNormal, out Vector3 forwardOnPlane, out Vector3 rightOnPlane)
	{
		forwardOnPlane = Vector3.zero;
		rightOnPlane = Vector3.zero;

		if (!m_IsInitialized || groundNormal.sqrMagnitude < 0.0001f)
		{
			return false;
		}

		Vector3 normal = groundNormal.normalized;

		if (m_IsMoveBasisDecoupled)
		{
			// 構え中および構え解除後のカメラ追従中は、移動基底を現在の接地面へ回転写像して直交基底を返す
			Quaternion basisRotation = CreateNormalAlignmentRotation(m_MoveBasisUp, normal, m_MoveBasisForward);
			forwardOnPlane = Vector3.ProjectOnPlane(basisRotation * m_MoveBasisForward, normal);
			if (forwardOnPlane.sqrMagnitude < 0.0001f)
			{
				return false;
			}

			forwardOnPlane.Normalize();

			Vector3 mappedRight = Vector3.ProjectOnPlane(basisRotation * m_MoveBasisRight, normal);
			mappedRight = Vector3.ProjectOnPlane(mappedRight, forwardOnPlane);
			rightOnPlane = mappedRight.sqrMagnitude > 0.0001f
				? mappedRight.normalized
				: Vector3.Cross(normal, forwardOnPlane).normalized;
			return true;
		}

		Quaternion effectiveRotation = GetEffectiveCameraRotation();
		if (!m_IsLandingAlignPending && IsCameraAlignedToUp(effectiveRotation, m_CurrentUp))
		{
			// 通常地上・エッジ歩行フェーズ: 現在のカメラ姿勢を現在法線から接地法線へ回転投影して直交基底を算出
			Quaternion upRotation = CreateNormalAlignmentRotation(m_CurrentUp, normal, effectiveRotation * Vector3.forward);
			effectiveRotation = upRotation * effectiveRotation;
		}

		return TryBuildCameraProjectedBasis(effectiveRotation, normal, out forwardOnPlane, out rightOnPlane);
	}

	private void HandleLanded()
	{
		if (!m_IsInitialized)
		{
			return;
		}

		BeginLandingAlign(GetCurrentGroundOrTransformUp());
	}

	/// <summary>
	/// 着地後の視線維持法線補正フェーズを開始します。
	/// </summary>
	/// <param name="landedNormal">着地した面の法線ベクトル</param>
	private void BeginLandingAlign(Vector3 landedNormal)
	{
		m_WasFalling = false;
		m_LandedSurfaceNormal = landedNormal;

		Quaternion effectiveRot = GetEffectiveCameraRotation();
		bool isAligned = IsCameraAlignedToUp(effectiveRot, landedNormal);

		// すでにカメラUpと着地面法線が一致し、ロールのズレもない場合は着地補正を行わず通常エッジ追従へ移行
		if (Vector3.Angle(m_CurrentUp, landedNormal) <= 0.5f && isAligned)
		{
			Quaternion snapRotation = CreateNormalAlignmentRotation(m_CurrentUp, landedNormal, effectiveRot * Vector3.forward);
			m_CameraRotation = (snapRotation * m_CameraRotation).normalized;
			m_CurrentUp = landedNormal;
			m_IsLandingAlignPending = false;
			m_IsLandingAlignStarted = false;
			return;
		}

		m_IsLandingAlignPending = true;
		m_IsLandingAlignStarted = !m_AlignOnlyWhenMoving;
	}

	/// <summary>
	/// 着地後フェーズ・自由回転後の正立フェーズ・通常エッジ歩行フェーズに応じてカメラ姿勢を更新します。
	/// </summary>
	private void UpdateCameraNormalAlignment()
	{
		Vector3 targetUp = GetCurrentGroundOrTransformUp();

		if (m_IsLandingAlignPending)
		{
			// 入力待機オプションが有効な場合、移動入力または視点操作が入るまで法線追従を待機
			if (!m_IsLandingAlignStarted)
			{
				bool hasMoveInput = m_InputReceiver != null && m_InputReceiver.MoveInput.sqrMagnitude > 0.001f;
				bool hasLookInput = m_InputReceiver != null &&
					Cursor.lockState == CursorLockMode.Locked &&
					m_InputReceiver.LookInput.sqrMagnitude > 0.0001f;
				if (hasMoveInput || hasLookInput)
				{
					m_IsLandingAlignStarted = true;
				}
				else
				{
					return;
				}
			}

			// 着地補正の途中で歩いて角・エッジを跨ぎ、着地した面から大きく法線が変化した場合はエッジ追従へ移行
			if (Vector3.Angle(m_LandedSurfaceNormal, targetUp) > 30.0f)
			{
				m_IsLandingAlignPending = false;
				m_IsLandingAlignStarted = false;
			}
		}

		// カメラのUpベクトル追従: RotateTowardsによる角速度上限で初速スパイクを排除し滑らかに追従
		float maxDegPerSec = m_MaxNormalDegreesPerSecond > 0f ? m_MaxNormalDegreesPerSecond : 90.0f;
		float alignSpeed = m_NormalAlignSpeed > 0f ? m_NormalAlignSpeed : 5.0f;
		Vector3 slerpedUp = Vector3.Slerp(m_CurrentUp, targetUp, alignSpeed * Time.deltaTime);
		Vector3 newUp = Vector3.RotateTowards(m_CurrentUp, slerpedUp, maxDegPerSec * Mathf.Deg2Rad * Time.deltaTime, 0f).normalized;

		Quaternion effectiveRot = GetEffectiveCameraRotation();
		Vector3 camForward = effectiveRot * Vector3.forward;

		if (m_IsLandingAlignPending)
		{
			// 着地・構え解除後フェーズ: 浅い角度は視線を維持してロールを正立させ、急角度着地は法線一体回転を混ぜて見やすくする
			float targetSinPitch = Mathf.Clamp(Vector3.Dot(camForward, targetUp), -1.0f, 1.0f);
			float absTargetEffectivePitch = Mathf.Abs(-Mathf.Asin(targetSinPitch) * Mathf.Rad2Deg);
			float safePitchAngle = m_LandingSafePitchAngle > 0f ? m_LandingSafePitchAngle : 45.0f;
			float maxBlendAngle = Mathf.Max(safePitchAngle + 5.0f, 85.0f);
			float followWeight = Mathf.InverseLerp(safePitchAngle, maxBlendAngle, absTargetEffectivePitch);

			Quaternion deltaUpRot = CreateNormalAlignmentRotation(m_CurrentUp, newUp, camForward);
			Quaternion followEffectiveRot = (deltaUpRot * effectiveRot).normalized;
			Quaternion desiredEffectiveRot = followEffectiveRot;

			float rollWeight = ComputeRollAlignmentWeight(camForward, newUp);
			if (rollWeight > 0.001f)
			{
				Quaternion uprightEffectiveRot = Quaternion.LookRotation(camForward, newUp);
				Quaternion blendedUpright = Quaternion.Slerp(effectiveRot, uprightEffectiveRot, rollWeight);
				desiredEffectiveRot = Quaternion.Slerp(blendedUpright, followEffectiveRot, followWeight);
			}

			float lookSpeed = GetLookAngularSpeedDegreesPerSecond();
			float landingMaxDegPerSec = Mathf.Min(maxDegPerSec + lookSpeed, 240.0f);
			float lerpRate = Mathf.Clamp01(alignSpeed * Time.deltaTime);
			Quaternion smoothedTarget = Quaternion.Slerp(effectiveRot, desiredEffectiveRot, lerpRate);
			Quaternion nextEffectiveRot = Quaternion.RotateTowards(effectiveRot, smoothedTarget, landingMaxDegPerSec * Time.deltaTime);
			m_CameraRotation = (nextEffectiveRot * Quaternion.Inverse(m_InitialCameraLocalRotation)).normalized;
			m_CurrentUp = newUp;

			bool upMatched = Vector3.Angle(m_CurrentUp, targetUp) <= 0.5f;
			bool rollMatched = rollWeight <= 0.05f || Quaternion.Angle(nextEffectiveRot, desiredEffectiveRot) <= 1.0f;
			if (upMatched && rollMatched)
			{
				m_IsLandingAlignPending = false;
				m_IsLandingAlignStarted = false;
			}
			return;
		}

		bool isAligned = IsCameraAlignedToUp(effectiveRot, m_CurrentUp);
		if (!isAligned)
		{
			// 頭上越え等でカメラが傾いている間、地上で移動入力が入った場合のみ視線を維持したままロールを正立させる
			bool isMoving = m_InputReceiver != null && m_InputReceiver.MoveInput.sqrMagnitude > 0.001f;
			if (!isMoving)
			{
				return;
			}

			float rollWeight = ComputePostFlipRollAlignmentWeight(camForward, newUp);
			if (rollWeight > 0.001f)
			{
				Quaternion uprightEffectiveRot = Quaternion.LookRotation(camForward, newUp);
				Quaternion targetEffectiveRot = Quaternion.Slerp(effectiveRot, uprightEffectiveRot, rollWeight);

				float baseRollSpeed = m_RollAlignBaseSpeed > 0f ? m_RollAlignBaseSpeed : 75.0f;
				float lookMultiplier = m_RollAlignLookSpeedMultiplier > 0f ? m_RollAlignLookSpeedMultiplier : 1.0f;
				float maxRollSpeed = m_RollAlignMaxSpeed > 0f ? m_RollAlignMaxSpeed : 240.0f;
				float rollAngularSpeed = Mathf.Min(
					baseRollSpeed + GetLookAngularSpeedDegreesPerSecond() * lookMultiplier,
					maxRollSpeed);

				float lerpRate = Mathf.Clamp01(alignSpeed * Time.deltaTime);
				Quaternion smoothedTarget = Quaternion.Slerp(effectiveRot, targetEffectiveRot, lerpRate);
				Quaternion nextEffectiveRot = Quaternion.RotateTowards(effectiveRot, smoothedTarget, rollAngularSpeed * Time.deltaTime);
				m_CameraRotation = (nextEffectiveRot * Quaternion.Inverse(m_InitialCameraLocalRotation)).normalized;
			}
			m_CurrentUp = newUp;
			return;
		}

		// 通常地上・エッジ歩行フェーズ: 法線の変化に合わせてカメラ姿勢全体を一体追従
		Quaternion upRotation = CreateNormalAlignmentRotation(m_CurrentUp, newUp, camForward);
		m_CameraRotation = (upRotation * m_CameraRotation).normalized;
		m_CurrentUp = newUp;
	}

	/// <summary>
	/// 180度逆向きの特異点を回避しながら、2つの法線間の回転クォータニオンを生成します。
	/// </summary>
	private Quaternion CreateNormalAlignmentRotation(Vector3 fromUp, Vector3 toUp, Vector3 referenceForward)
	{
		if (Vector3.Dot(fromUp, toUp) < -0.999f)
		{
			Vector3 rightAxis = Vector3.Cross(fromUp, referenceForward);
			if (rightAxis.sqrMagnitude < 0.0001f)
			{
				rightAxis = Vector3.Cross(fromUp, Vector3.right);
				if (rightAxis.sqrMagnitude < 0.0001f)
				{
					rightAxis = Vector3.Cross(fromUp, Vector3.forward);
				}
			}

			return Quaternion.AngleAxis(180.0f, rightAxis.normalized);
		}

		return Quaternion.FromToRotation(fromUp, toUp);
	}

	private Quaternion GetEffectiveCameraRotation()
	{
		return (m_CameraRotation * m_InitialCameraLocalRotation).normalized;
	}

	private bool IsCameraAlignedToUp(Quaternion effectiveRotation, Vector3 upVector)
	{
		Vector3 camUp = effectiveRotation * Vector3.up;
		Vector3 camRight = effectiveRotation * Vector3.right;
		return Mathf.Abs(Vector3.Dot(camRight, upVector)) <= 0.05f &&
			Vector3.Dot(camUp, upVector) >= -0.05f;
	}

	private Vector3 GetActiveYawAxis()
	{
		bool isFalling = m_GravityMover != null && m_GravityMover.IsFalling;
		bool isGrounded = m_GroundDetector == null || m_GroundDetector.IsGrounded;
		bool isAimHolding = m_PlayerController != null && m_PlayerController.IsAimHolding;
		Quaternion effectiveRot = GetEffectiveCameraRotation();

		if (!isFalling &&
			isGrounded &&
			!isAimHolding &&
			!m_IsLandingAlignPending &&
			IsCameraAlignedToUp(effectiveRot, m_CurrentUp))
		{
			return m_CurrentUp;
		}

		return effectiveRot * Vector3.up;
	}

	private static float ComputeRollAlignmentWeight(Vector3 lookForward, Vector3 targetUp)
	{
		float absDot = Mathf.Abs(Vector3.Dot(lookForward, targetUp));
		return 1.0f - Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(m_SteepBlendStartDot, m_SteepBlendEndDot, absDot));
	}

	private float ComputePostFlipRollAlignmentWeight(Vector3 lookForward, Vector3 targetUp)
	{
		float startClearance = m_RollAlignStartClearanceAngle > 0f ? m_RollAlignStartClearanceAngle : 25.0f;
		float fullClearance = m_RollAlignFullClearanceAngle > 0f ? m_RollAlignFullClearanceAngle : 55.0f;
		if (fullClearance <= startClearance + 1.0f)
		{
			fullClearance = startClearance + 1.0f;
		}

		float absDot = Mathf.Clamp(Mathf.Abs(Vector3.Dot(lookForward, targetUp)), 0.0f, 1.0f);
		float clearanceAngle = Mathf.Acos(absDot) * Mathf.Rad2Deg;
		return Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(startClearance, fullClearance, clearanceAngle));
	}

	private float GetLookAngularSpeedDegreesPerSecond()
	{
		if (m_InputReceiver == null || Cursor.lockState != CursorLockMode.Locked || Time.deltaTime <= 0.0001f)
		{
			return 0.0f;
		}

		float lookMagnitude = m_InputReceiver.LookInput.magnitude;
		return (lookMagnitude * m_MouseSensitivity) / Time.deltaTime;
	}

	private void UpdateMoveBasisDuringAim(Vector3 targetUp)
	{
		Vector2 moveInput = m_InputReceiver != null ? m_InputReceiver.MoveInput : Vector2.zero;
		if (moveInput.sqrMagnitude <= 0.001f)
		{
			// 停止中は入力アンカーをリセットし、常に現在の画面見え方に合わせて移動基底を更新する
			m_HasLockedMoveInputDir = false;
			UpdateMoveBasisFromCurrentCamera(targetUp);
			return;
		}

		Vector2 inputDir = moveInput.normalized;
		float relockAngle = m_MoveBasisRelockAngle > 0f ? m_MoveBasisRelockAngle : 45.0f;

		if (!m_HasLockedMoveInputDir || Vector2.Angle(m_LockedMoveInputDir, inputDir) >= relockAngle)
		{
			// 新規入力または一定角度以上のスティック方向変更時は、現在の画面基準へ即座に再同期する
			UpdateMoveBasisFromCurrentCamera(targetUp);
			m_LockedMoveInputDir = inputDir;
			m_HasLockedMoveInputDir = true;
			return;
		}

		// 同一方向への入力継続中はエッジ跨ぎでの反転を防ぐため面沿いに平行追従させる
		AdvanceMoveBasis(targetUp);
	}

	private static bool TryBuildCameraProjectedBasis(
		Quaternion effectiveCameraRotation,
		Vector3 groundNormal,
		out Vector3 forwardOnPlane,
		out Vector3 rightOnPlane)
	{
		forwardOnPlane = Vector3.zero;
		rightOnPlane = Vector3.zero;

		if (groundNormal.sqrMagnitude < 0.0001f)
		{
			return false;
		}

		Vector3 normal = groundNormal.normalized;
		Vector3 camForward = effectiveCameraRotation * Vector3.forward;
		Vector3 camUp = effectiveCameraRotation * Vector3.up;
		Vector3 camRight = effectiveCameraRotation * Vector3.right;

		forwardOnPlane = ComputeBlendedForwardOnPlane(camForward, camUp, normal);
		if (forwardOnPlane.sqrMagnitude < 0.0001f)
		{
			return false;
		}

		forwardOnPlane.Normalize();

		// グラム・シュミット直交化で前後軸成分を取り除き、必ず直交する右方基底を得る
		Vector3 projectedRight = Vector3.ProjectOnPlane(camRight, normal);
		projectedRight = Vector3.ProjectOnPlane(projectedRight, forwardOnPlane);
		if (projectedRight.sqrMagnitude > 0.001f)
		{
			rightOnPlane = projectedRight.normalized;
			return true;
		}

		rightOnPlane = Vector3.Cross(normal, forwardOnPlane);
		if (rightOnPlane.sqrMagnitude < 0.0001f)
		{
			return false;
		}

		rightOnPlane.Normalize();
		return true;
	}

	/// <summary>
	/// 地上移動用の基準基底を現在のカメラ姿勢に同期し、分離状態を解除します。
	/// </summary>
	private void SyncMoveBasisToCamera()
	{
		Vector3 targetUp = m_CurrentUp.sqrMagnitude > 0.0001f ? m_CurrentUp.normalized : GetCurrentGroundOrTransformUp();
		UpdateMoveBasisFromCurrentCamera(targetUp);
		m_IsMoveBasisDecoupled = false;
		m_HasLockedMoveInputDir = false;
	}

	private void UpdateMoveBasisFromCurrentCamera(Vector3 targetUp)
	{
		Vector3 normal = targetUp.sqrMagnitude > 0.0001f ? targetUp.normalized : Vector3.up;
		if (TryBuildCameraProjectedBasis(GetEffectiveCameraRotation(), normal, out Vector3 camForwardOnPlane, out Vector3 camRightOnPlane))
		{
			m_MoveBasisUp = normal;
			m_MoveBasisForward = camForwardOnPlane;
			m_MoveBasisRight = camRightOnPlane;
			return;
		}

		Vector3 fallbackForward = Vector3.Cross(normal, Vector3.right);
		if (fallbackForward.sqrMagnitude < 0.0001f)
		{
			fallbackForward = Vector3.Cross(normal, Vector3.forward);
		}
		m_MoveBasisUp = normal;
		m_MoveBasisForward = fallbackForward.normalized;
		m_MoveBasisRight = Vector3.Cross(normal, m_MoveBasisForward).normalized;
	}

	/// <summary>
	/// カメラを回転させずに、地上移動用の基準基底だけを現在の接地面法線へ平行移動追従させます。
	/// </summary>
	private void AdvanceMoveBasis(Vector3 targetUp)
	{
		if (targetUp.sqrMagnitude < 0.0001f)
		{
			return;
		}

		Vector3 normalizedTargetUp = targetUp.normalized;
		Quaternion upRotation = CreateNormalAlignmentRotation(m_MoveBasisUp, normalizedTargetUp, m_MoveBasisForward);

		Vector3 rotatedForward = Vector3.ProjectOnPlane(upRotation * m_MoveBasisForward, normalizedTargetUp);
		if (rotatedForward.sqrMagnitude < 0.0001f)
		{
			UpdateMoveBasisFromCurrentCamera(normalizedTargetUp);
			return;
		}
		rotatedForward.Normalize();

		Vector3 rotatedRight = Vector3.ProjectOnPlane(upRotation * m_MoveBasisRight, normalizedTargetUp);
		rotatedRight = Vector3.ProjectOnPlane(rotatedRight, rotatedForward);
		if (rotatedRight.sqrMagnitude < 0.0001f)
		{
			rotatedRight = Vector3.Cross(normalizedTargetUp, rotatedForward);
		}

		m_MoveBasisUp = normalizedTargetUp;
		m_MoveBasisForward = rotatedForward;
		m_MoveBasisRight = rotatedRight.normalized;
	}

	/// <summary>
	/// 構え解除後、カメラの法線追従に合わせて分離されていた移動基底を滑らかにカメラ基準へ復帰させます。
	/// </summary>
	private void UpdateDecoupledMoveBasisAfterAim()
	{
		Vector3 targetUp = GetCurrentGroundOrTransformUp();
		bool isMoving = m_InputReceiver != null && m_InputReceiver.MoveInput.sqrMagnitude > 0.001f;

		// 立ち止まっている場合は現在の画面基準へ即座に合わせる
		if (!isMoving)
		{
			if (m_IsLandingAlignPending)
			{
				UpdateMoveBasisFromCurrentCamera(targetUp);
			}
			else
			{
				SyncMoveBasisToCamera();
			}
			return;
		}

		if (m_IsLandingAlignPending)
		{
			AdvanceMoveBasis(targetUp);
			return;
		}

		AdvanceMoveBasis(m_CurrentUp);
		if (!TryBuildCameraProjectedBasis(GetEffectiveCameraRotation(), m_MoveBasisUp, out Vector3 targetForward, out Vector3 targetRight))
		{
			SyncMoveBasisToCamera();
			return;
		}

		float angleDiff = Vector3.SignedAngle(m_MoveBasisForward, targetForward, m_MoveBasisUp);
		if (Mathf.Abs(angleDiff) <= 1.0f)
		{
			SyncMoveBasisToCamera();
			return;
		}

		float maxStepDeg = 360.0f * Time.deltaTime;
		float stepDeg = Mathf.Clamp(angleDiff, -maxStepDeg, maxStepDeg);
		Quaternion stepRot = Quaternion.AngleAxis(stepDeg, m_MoveBasisUp);
		Vector3 nextForward = Vector3.ProjectOnPlane(stepRot * m_MoveBasisForward, m_MoveBasisUp);
		if (nextForward.sqrMagnitude > 0.0001f)
		{
			m_MoveBasisForward = nextForward.normalized;
			Vector3 nextRight = Vector3.ProjectOnPlane(stepRot * m_MoveBasisRight, m_MoveBasisUp);
			nextRight = Vector3.ProjectOnPlane(nextRight, m_MoveBasisForward);
			m_MoveBasisRight = nextRight.sqrMagnitude > 0.0001f
				? nextRight.normalized
				: targetRight;
		}
	}

	/// <summary>
	/// 視線ベクトルと法線が平行に近づく特異点領域において、カメラ上下軸の平面投影へ滑らかにブレンドした前方ベクトルを返します。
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

	private Vector3 GetCurrentGroundOrTransformUp()
	{
		return (m_GroundDetector != null && m_GroundDetector.CurrentGroundNormal.sqrMagnitude > 0.001f)
			? m_GroundDetector.CurrentGroundNormal.normalized
			: transform.up;
	}

	private void OnDestroy()
	{
		// Playerのマテリアルを元に戻す。
		SetPlayerTransparency(false);

		// 実行時に生成した半透明マテリアルを破棄する。
		foreach (PlayerRendererMaterialData data in m_PlayerMaterialData)
		{
			foreach (Material material in data.m_TransparentMaterials)
			{
				if (material != null)
				{
					Destroy(material);
				}
			}
		}

		m_PlayerMaterialData.Clear();
		if (m_GravityMover != null)
		{
			m_GravityMover.OnLanded -= HandleLanded;
		}

		// 独立させたピボットオブジェクトのクリーンアップ
		if (m_CameraPivot != null && m_CameraPivot.parent == null)
		{
			Destroy(m_CameraPivot.gameObject);
		}
	}

	/// <summary>
	/// 高速移動開始時のカメラ演出。
	/// FOVを広げ、カメラシェイクを発生させます。
	/// </summary>
	public void PlayFallEffect()
	{
		// FOVを高速移動用へ変更
		StartFOVChange(m_FallFOV);

		// カメラシェイク
		PlayCameraShake();
	}

	/// <summary>
	/// 外部から呼び出されたとき、
	/// 高速移動時のFOVを通常値へ戻します。
	/// </summary>
	public void RestoreFOV()
	{
		StartFOVChange(m_NormalFOV);
	}

	/// <summary>
	/// 以前の視点・追従速度・着地補正・FOV演出を破棄して復帰先へ即時配置します。
	/// </summary>
	/// <param name="position">復帰先のワールド座標</param>
	/// <param name="rotation">復帰先のワールド回転</param>
	/// <param name="preserveOrientation">待機中の視点方向をそのまま引き継ぐ場合はtrue</param>
	public void ResetForRespawn(Vector3 position, Quaternion rotation, bool preserveOrientation = false)
	{
		if (m_NetworkObject != null && !m_NetworkObject.IsOwner) return;
		m_ViewResetTween?.Kill();
		m_ViewResetTween = null;
		if (m_FOVCoroutine != null)
		{
			StopCoroutine(m_FOVCoroutine);
			m_FOVCoroutine = null;
		}

		SetPlayerTransparency(false);
		m_PositionVelocity = Vector3.zero;
		m_WasFalling = false;
		m_WasAimHolding = false;
		m_IsLandingAlignPending = false;
		m_IsLandingAlignStarted = false;
		m_IsResettingView = false;

		if (!preserveOrientation || m_CurrentUp.sqrMagnitude < 0.001f)
		{
			m_CurrentUp = (rotation * Vector3.up).normalized;
			Vector3 forward = (rotation * Vector3.forward).normalized;
			m_CameraRotation = (Quaternion.LookRotation(forward, m_CurrentUp) * Quaternion.Euler(12.0f, 0.0f, 0.0f)).normalized;
			m_LandedSurfaceNormal = m_CurrentUp;
		}

		SyncMoveBasisToCamera();
		ApplyCameraPoseImmediate(position, false);
		UpdateCameraCollision();
	}

	private void ApplyCameraPoseImmediate(Vector3 position, bool resetBrain)
	{
		if (m_CameraPivot != null)
		{
			m_CameraPivot.SetPositionAndRotation(position, m_CameraRotation);
		}

		if (m_CinemachineCamera != null)
		{
			m_CinemachineCamera.transform.SetLocalPositionAndRotation(m_InitialCameraLocalPosition, m_InitialCameraLocalRotation);
			if (m_NormalFOV > 0.0f)
			{
				m_CinemachineCamera.Lens.FieldOfView = m_NormalFOV;
			}
			// Cinemachine内の追従補間にも以前の位置を残さず、その場で再評価します。
			m_CinemachineCamera.PreviousStateIsValid = false;
			m_CinemachineCamera.InternalUpdateCameraState(m_CurrentUp, -1f);
		}

		if (resetBrain && Camera.main != null && Camera.main.TryGetComponent<CinemachineBrain>(out CinemachineBrain brain))
		{
			brain.ResetState();
		}
	}

	/// <summary>
	/// カメラシェイクを発生させます。
	/// </summary>
	private void PlayCameraShake()
	{
		if (m_ImpulseSource == null)
		{
			return;
		}

		m_ImpulseSource.GenerateImpulse();
	}

	/// <summary>
	/// 指定したFOVまで徐々に変更します。
	/// </summary>
	private void StartFOVChange(float targetFOV)
	{
		if (m_CinemachineCamera == null)
		{
			return;
		}

		if (m_FOVCoroutine != null)
		{
			StopCoroutine(m_FOVCoroutine);
		}

		m_FOVCoroutine =
			StartCoroutine(ChangeFOVRoutine(targetFOV));
	}

	private System.Collections.IEnumerator ChangeFOVRoutine(
		float targetFOV)
	{
		float startFOV =
			m_CinemachineCamera.Lens.FieldOfView;

		float elapsedTime = 0.0f;

		while (elapsedTime < m_FOVChangeDuration)
		{
			elapsedTime += Time.deltaTime;

			float normalizedTime =
				Mathf.Clamp01(
					elapsedTime / m_FOVChangeDuration);

			float curveValue =
				m_FOVCurve.Evaluate(normalizedTime);

			m_CinemachineCamera.Lens.FieldOfView =
				Mathf.Lerp(
					startFOV,
					targetFOV,
					curveValue);

			yield return null;
		}

		m_CinemachineCamera.Lens.FieldOfView = targetFOV;
		m_FOVCoroutine = null;
	}

	/// <summary>
	/// プレイヤーの前方向に視点を滑らかにリセットします。
	/// </summary>
	public void ResetView()
	{
		// 初期化前なら何もしない
		if (!m_IsInitialized)
		{
			return;
		}

		// 接地面の法線を取得
		Vector3 upDirection = GetCurrentGroundOrTransformUp();

		// プレイヤーの前方向を接地面に沿わせる
		Vector3 forwardDirection =
			Vector3.ProjectOnPlane(
				transform.forward,
				upDirection);

		// 前方向が取得できない場合は現在の視線方向を利用
		if (forwardDirection.sqrMagnitude < 0.001f)
		{
			forwardDirection =
				Vector3.ProjectOnPlane(
					GetEffectiveCameraRotation() * Vector3.forward,
					upDirection);
		}

		if (forwardDirection.sqrMagnitude < 0.001f)
		{
			return;
		}

		forwardDirection.Normalize();

		// 以前のリセット処理が残っていれば停止
		if (m_ViewResetTween != null &&
			m_ViewResetTween.IsActive())
		{
			m_ViewResetTween.Kill();
		}

		// 視点リセット実行時は着地補正待機状態および移動基底分離を解除
		m_IsLandingAlignPending = false;
		m_IsLandingAlignStarted = false;
		m_IsMoveBasisDecoupled = false;

		// リセット中は通常のカメラ制御を停止
		m_IsResettingView = true;

		float resetDuration = m_ViewResetDuration > 0f ? m_ViewResetDuration : 0.4f;
		Quaternion startRotation = m_CameraRotation;
		Quaternion targetRotation = (Quaternion.LookRotation(forwardDirection, upDirection) * Quaternion.Euler(12.0f, 0.0f, 0.0f)).normalized;

		// 現在の値から目標値まで滑らかに補間する
		m_ViewResetTween = DOTween.Sequence();

		m_ViewResetTween.Join(
			DOTween.To(
				() => m_CurrentUp,
				value => m_CurrentUp = value,
				upDirection,
				resetDuration));

		m_ViewResetTween.Join(
			DOTween.To(
				() => 0.0f,
				t => m_CameraRotation = Quaternion.Slerp(startRotation, targetRotation, t),
				1.0f,
				resetDuration));

		// 終わりに向けてゆっくり減速する
		m_ViewResetTween.SetEase(Ease.OutCubic);

		m_ViewResetTween.OnComplete(() =>
		{
			// 最終的な値を正確に設定
			m_CurrentUp = upDirection;
			m_CameraRotation = targetRotation;
			SyncMoveBasisToCamera();

			// 通常のカメラ制御を再開
			m_IsResettingView = false;
		});
	}
}
