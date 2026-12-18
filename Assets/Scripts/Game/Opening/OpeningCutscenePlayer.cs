using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 試合開始時のオープニングカットシーンカメラ再生(プレイヤー画面および観戦画面)を制御します。
/// 再生開始時のローディングワイプ解除、Spline上の移動と局所的な注視制御、
/// および終了時の短いワイプを挟んだ通常カメラ・HUDへの復帰を担当します。
/// </summary>
public class OpeningCutscenePlayer : MonoBehaviour
{
	private sealed class TrackRunner
	{
		private readonly Camera m_Camera;
		private readonly OpeningCutsceneSequence m_Sequence;
		private readonly bool m_MirrorAroundCenter;
		private readonly Vector3 m_StageCenter;
		private readonly bool m_AllowSegmentWipe;

		private int m_SegmentIndex;
		private float m_SegmentElapsed;
		private bool m_IsCompleted;
		private bool m_IsWaitingWipe;
		private bool m_HasAppliedInitialPose;

		public bool IsCompleted => m_IsCompleted;
		public Camera Camera => m_Camera;

		public TrackRunner(
			Camera camera,
			OpeningCutsceneSequence sequence,
			bool mirrorAroundCenter,
			Vector3 stageCenter,
			bool allowSegmentWipe)
		{
			m_Camera = camera;
			m_Sequence = sequence;
			m_MirrorAroundCenter = mirrorAroundCenter;
			m_StageCenter = stageCenter;
			m_AllowSegmentWipe = allowSegmentWipe;
		}

		public bool InitializeAtStart()
		{
			if (m_Camera == null || m_Sequence == null)
			{
				m_IsCompleted = true;
				return false;
			}

			m_SegmentIndex = FindNextValidSegmentIndex(0);
			if (m_SegmentIndex < 0)
			{
				m_IsCompleted = true;
				return false;
			}

			m_SegmentElapsed = 0f;
			m_IsCompleted = false;
			m_IsWaitingWipe = false;
			m_HasAppliedInitialPose = false;
			ApplySegmentPose(m_Sequence.GetSegment(m_SegmentIndex), 0f, true);
			m_HasAppliedInitialPose = true;
			return true;
		}

		public void Tick(float deltaTime)
		{
			if (m_IsCompleted || m_IsWaitingWipe || m_Camera == null || m_Sequence == null)
			{
				return;
			}

			OpeningCutsceneSegment segment = m_Sequence.GetSegment(m_SegmentIndex);
			if (segment == null || !segment.IsValid)
			{
				AdvanceToNextSegment();
				return;
			}

			float duration = segment.Duration;
			m_SegmentElapsed += deltaTime;
			float normalized = Mathf.Clamp01(m_SegmentElapsed / duration);

			ApplySegmentPose(segment, normalized, !m_HasAppliedInitialPose);
			m_HasAppliedInitialPose = true;

			if (m_SegmentElapsed >= duration)
			{
				AdvanceToNextSegment();
			}
		}

		private void AdvanceToNextSegment()
		{
			OpeningCutsceneSegment finishedSegment = m_Sequence.GetSegment(m_SegmentIndex);
			int nextIndex = FindNextValidSegmentIndex(m_SegmentIndex + 1);
			if (nextIndex < 0)
			{
				m_IsCompleted = true;
				return;
			}

			bool shouldWipe = m_AllowSegmentWipe &&
				finishedSegment != null &&
				finishedSegment.UseWipeTransitionAfter &&
				MatchLoadingOverlayController.Instance != null;

			if (shouldWipe)
			{
				m_IsWaitingWipe = true;
				MatchLoadingOverlayController.Instance.PlayShortWipeBetweenCuts(
					-1f,
					() =>
					{
						m_SegmentIndex = nextIndex;
						m_SegmentElapsed = 0f;
						m_HasAppliedInitialPose = false;
						OpeningCutsceneSegment nextSeg = m_Sequence.GetSegment(m_SegmentIndex);
						ApplySegmentPose(nextSeg, 0f, true);
						m_HasAppliedInitialPose = true;
					},
					() =>
					{
						m_IsWaitingWipe = false;
					});
				return;
			}

			m_SegmentIndex = nextIndex;
			m_SegmentElapsed = 0f;
			m_HasAppliedInitialPose = false;
			ApplySegmentPose(m_Sequence.GetSegment(m_SegmentIndex), 0f, true);
			m_HasAppliedInitialPose = true;
		}

		private int FindNextValidSegmentIndex(int startIndex)
		{
			for (int i = startIndex; i < m_Sequence.SegmentCount; i++)
			{
				OpeningCutsceneSegment seg = m_Sequence.GetSegment(i);
				if (seg != null && seg.IsValid)
				{
					return i;
				}
			}

			return -1;
		}

		private void ApplySegmentPose(OpeningCutsceneSegment segment, float normalizedElapsed, bool snapImmediate)
		{
			if (segment == null || m_Camera == null)
			{
				return;
			}

			if (!segment.Evaluate(
				normalizedElapsed,
				m_MirrorAroundCenter,
				m_StageCenter,
				m_Camera.transform.rotation,
				m_HasAppliedInitialPose && !snapImmediate,
				out Vector3 position,
				out Quaternion targetRotation))
			{
				return;
			}

			m_Camera.fieldOfView = segment.FieldOfView;
			m_Camera.transform.position = position;

			float smoothTime = segment.RotationSmoothTime;
			if (snapImmediate || smoothTime <= 0.001f)
			{
				m_Camera.transform.rotation = targetRotation;
			}
			else
			{
				float lerpFactor = 1f - Mathf.Exp(-Time.deltaTime / smoothTime);
				m_Camera.transform.rotation = Quaternion.Slerp(m_Camera.transform.rotation, targetRotation, lerpFactor);
			}
		}
	}

	private const float m_DefaultEndWipeDuration = 0.25f;

	[Header("プレイヤー視点カットシーン(Red / Blue)")]
	[SerializeField] private OpeningCutsceneSequence m_RedTeamSequence;
	[SerializeField] private OpeningCutsceneSequence m_BlueTeamSequence;

	[Tooltip("ONかつBlue用シーケンスが空の場合、Red用パスをステージ中心基準でY軸180度反転して使用します")]
	[SerializeField] private bool m_MirrorBlueFromRed;

	[Tooltip("点対称反転の基準となるステージ中心Transform(未設定時はワールド原点)")]
	[SerializeField] private Transform m_StageCenter;

	[Header("観戦カメラ用カットシーン")]
	[SerializeField] private OpeningCutsceneSequence m_SpectatorSequence;

	[Header("Display 1 カメラ設定")]
	[Tooltip("プレイヤー画面で使用するカットシーン用カメラ(未設定時はMain Cameraを再利用)")]
	[SerializeField] private Camera m_Display1CutsceneCamera;

	[Header("終了時ワイプ・HUD制御設定")]
	[Tooltip("ONにするとカットシーン終了時の短いワイプ遷移を省略して即時切替します")]
	[SerializeField] private bool m_SkipEndWipe;

	[Tooltip("終了時の短いワイプ片道時間(秒、0以下で既定値0.25秒)")]
	[SerializeField] private float m_EndWipeDuration;

	[Tooltip("カットシーン中に一時非表示にするCanvas(MatchHud等)")]
	[SerializeField] private Canvas[] m_HiddenHudCanvases;

	[Tooltip("ONにするとローカルプレイヤー配下のHUD用Canvasを非表示にせず維持します")]
	[SerializeField] private bool m_KeepLocalPlayerHudCanvases;

	[Header("デバッグスキップ設定")]
	[Tooltip("デバッグビルド時に開幕ムービーをスキップするInputAction(未設定時はSpace/Enter/ゲームパッドSouthまたはSelectでスキップ)")]
	[SerializeField] private InputActionReference m_DebugSkipAction;

	/// <summary>
	/// シーン内でオープニングカットシーンを再生中かどうかを取得します。
	/// </summary>
	public static bool IsCutsceneActive { get; private set; }

	/// <summary>
	/// このコンポーネントが現在カットシーンを進行中かどうかを取得します。
	/// </summary>
	public bool IsPlaying => m_IsPlaying;

	private readonly List<Canvas> m_HiddenCanvases = new List<Canvas>(16);
	private readonly List<TrackRunner> m_ActiveRunners = new List<TrackRunner>(2);

	private Camera m_AutoCreatedDisplay1Camera;
	private Camera m_ActiveDisplay1Camera;
	private Camera m_DisabledMainCamera;
	private Camera m_ReusedMainCamera;
	private CinemachineBrain m_ReusedMainCameraBrain;
	private bool m_SavedMainCameraBrainEnabled;
	private float m_SavedMainCameraFov;
	private bool m_HasSavedMainCameraState;
	private Camera m_ActiveSpectatorCamera;
	private float m_SavedSpectatorFov;
	private bool m_HasSavedSpectatorFov;

	private Action m_OnCompletedCallback;
	private bool m_IsPlaying;
	private bool m_IsWaitingReveal;
	private bool m_IsFinishingWipe;
	private InputAction m_RuntimeDebugSkipAction;
	private bool m_DebugSkipActionTriggered;
	private InGamePauseMenuController m_CachedPauseMenu;
	private StaffInspectionMenuController m_CachedStaffMenu;

	private void Awake()
	{
		IsCutsceneActive = false;
		m_CachedPauseMenu = FindFirstObjectByType<InGamePauseMenuController>(FindObjectsInactive.Include);
		m_CachedStaffMenu = FindFirstObjectByType<StaffInspectionMenuController>(FindObjectsInactive.Include);
		PlayerController.OnAnyPlayerNetworkSpawned += HandleAnyPlayerNetworkSpawned;
	}

	private void OnEnable()
	{
		BindDebugSkipAction();
	}

	private void OnDisable()
	{
		UnbindDebugSkipAction();

		if (m_IsPlaying)
		{
			Stop();
		}
	}

	private void OnDestroy()
	{
		DisposeDebugSkipAction();
		PlayerController.OnAnyPlayerNetworkSpawned -= HandleAnyPlayerNetworkSpawned;
		if (m_IsPlaying)
		{
			Stop();
		}
	}

	private void Update()
	{
		if (ShouldProcessDebugSkip() && ConsumeDebugSkipInput())
		{
			ExecuteDebugSkip();
		}
	}

	private void LateUpdate()
	{
		if (!m_IsPlaying || m_IsWaitingReveal || m_IsFinishingWipe)
		{
			return;
		}

		bool allCompleted = true;
		for (int i = 0; i < m_ActiveRunners.Count; i++)
		{
			TrackRunner runner = m_ActiveRunners[i];
			if (!runner.IsCompleted)
			{
				runner.Tick(Time.deltaTime);
			}

			if (!runner.IsCompleted)
			{
				allCompleted = false;
			}
		}

		if (allCompleted)
		{
			BeginFinishSequence();
		}
	}

	/// <summary>
	/// オープニングカットシーンを開始します。有効なSplineが設定されていない場合はfalseを返します。
	/// </summary>
	public bool Play(Action onCompleted = null)
	{
		if (m_IsPlaying)
		{
			Stop();
		}

		if (!SetupTrackRunners())
		{
			MatchLoadingOverlayController.Instance?.RevealWithWipe();
			return false;
		}

		m_OnCompletedCallback = onCompleted;
		m_IsPlaying = true;
		m_IsFinishingWipe = false;
		IsCutsceneActive = true;

		HideHudCanvases();

		if (MatchLoadingOverlayController.Instance != null)
		{
			m_IsWaitingReveal = true;
			MatchLoadingOverlayController.Instance.RevealWithWipe(
				onWipeStarted: () =>
				{
					m_IsWaitingReveal = false;
				});
		}
		else
		{
			m_IsWaitingReveal = false;
		}

		return true;
	}

	/// <summary>
	/// 再生中のカットシーンを停止し、カメラ・HUDを通常状態へ復元します。
	/// 必要に応じてローディング・トランジション用オーバーレイも即時解除します。
	/// </summary>
	public void Stop(bool hideLoadingOverlay = false)
	{
		bool wasPlaying = m_IsPlaying;
		m_ActiveRunners.Clear();
		m_OnCompletedCallback = null;
		m_IsPlaying = false;
		m_IsWaitingReveal = false;
		m_IsFinishingWipe = false;
		IsCutsceneActive = false;

		if (wasPlaying)
		{
			RestoreCameras();
			RestoreHudCanvases();
		}

		if (hideLoadingOverlay)
		{
			MatchLoadingOverlayController.Instance?.HideImmediate();
		}
	}

	private bool SetupTrackRunners()
	{
		m_ActiveRunners.Clear();
		Vector3 center = m_StageCenter != null ? m_StageCenter.position : Vector3.zero;
		bool isDisplay1Spectator = SpectatorDisplayManager.IsDisplay1Spectator;
		Camera spectatorCam = SpectatorDisplayManager.ActiveSpectatorCamera;

		if (isDisplay1Spectator)
		{
			if (spectatorCam != null && m_SpectatorSequence != null && m_SpectatorSequence.HasAnyValidSegment())
			{
				SaveSpectatorCameraState(spectatorCam);
				TrackRunner spectatorRunner = new TrackRunner(spectatorCam, m_SpectatorSequence, false, center, true);
				if (spectatorRunner.InitializeAtStart())
				{
					m_ActiveRunners.Add(spectatorRunner);
				}
			}

			return m_ActiveRunners.Count > 0;
		}

		// プレイヤー端末(またはプレイヤー兼任ホスト)のDisplay 1用トラックを構築
		if (TryResolvePlayerSequence(out OpeningCutsceneSequence playerSeq, out bool mirrorBlue))
		{
			Camera display1Cam = ActivateDisplay1Camera();
			if (display1Cam != null)
			{
				TrackRunner playerRunner = new TrackRunner(display1Cam, playerSeq, mirrorBlue, center, true);
				if (playerRunner.InitializeAtStart())
				{
					m_ActiveRunners.Add(playerRunner);
				}
				else
				{
					RestoreDisplay1Camera();
				}
			}
		}

		// ホスト兼任時などDisplay 2で観戦カメラが稼働している場合は観戦用トラックも同時進行
		if (spectatorCam != null &&
			spectatorCam != m_ActiveDisplay1Camera &&
			m_SpectatorSequence != null &&
			m_SpectatorSequence.HasAnyValidSegment())
		{
			SaveSpectatorCameraState(spectatorCam);
			TrackRunner spectatorRunner = new TrackRunner(spectatorCam, m_SpectatorSequence, false, center, false);
			if (spectatorRunner.InitializeAtStart())
			{
				m_ActiveRunners.Add(spectatorRunner);
			}
		}

		return m_ActiveRunners.Count > 0;
	}

	private bool TryResolvePlayerSequence(out OpeningCutsceneSequence sequence, out bool mirrorAroundCenter)
	{
		ETeamType localTeam = ResolveLocalTeam();

		if (localTeam == ETeamType.Blue)
		{
			if (m_BlueTeamSequence != null && m_BlueTeamSequence.HasAnyValidSegment())
			{
				sequence = m_BlueTeamSequence;
				mirrorAroundCenter = false;
				return true;
			}

			if (m_MirrorBlueFromRed && m_RedTeamSequence != null && m_RedTeamSequence.HasAnyValidSegment())
			{
				sequence = m_RedTeamSequence;
				mirrorAroundCenter = true;
				return true;
			}
		}

		if (m_RedTeamSequence != null && m_RedTeamSequence.HasAnyValidSegment())
		{
			sequence = m_RedTeamSequence;
			mirrorAroundCenter = false;
			return true;
		}

		if (m_SpectatorSequence != null && m_SpectatorSequence.HasAnyValidSegment())
		{
			sequence = m_SpectatorSequence;
			mirrorAroundCenter = false;
			return true;
		}

		sequence = null;
		mirrorAroundCenter = false;
		return false;
	}

	private static ETeamType ResolveLocalTeam()
	{
		if (NetworkManager.Singleton != null && NetworkManager.Singleton.LocalClient != null)
		{
			NetworkObject localPlayerObj = NetworkManager.Singleton.LocalClient.PlayerObject;
			if (localPlayerObj != null)
			{
				PlayerNetworkProfile profile = localPlayerObj.GetComponent<PlayerNetworkProfile>();
				if (profile != null && profile.Team != ETeamType.None)
				{
					return profile.Team;
				}
			}

			if (SessionPlayerDataStore.Instance != null)
			{
				LobbyPlayerData data = SessionPlayerDataStore.Instance.GetOrCreatePlayerData(
					NetworkManager.Singleton.LocalClientId);
				if (data.Team != ETeamType.None)
				{
					return data.Team;
				}
			}
		}

		return LocalPlayerProfilePreferences.GetAssignedTeam();
	}

	private Camera ActivateDisplay1Camera()
	{
		if (m_Display1CutsceneCamera == null)
		{
			Camera existingMainCam = Camera.main;
			if (existingMainCam != null)
			{
				m_ReusedMainCamera = existingMainCam;
				m_SavedMainCameraFov = existingMainCam.fieldOfView;
				m_ReusedMainCameraBrain = existingMainCam.GetComponent<CinemachineBrain>();
				if (m_ReusedMainCameraBrain != null)
				{
					m_SavedMainCameraBrainEnabled = m_ReusedMainCameraBrain.enabled;
					m_ReusedMainCameraBrain.enabled = false;
				}
				m_HasSavedMainCameraState = true;
				m_ActiveDisplay1Camera = existingMainCam;
				return existingMainCam;
			}
		}

		Camera cam = GetOrCreateDisplay1Camera();
		if (cam == null)
		{
			return null;
		}

		m_ActiveDisplay1Camera = cam;
		Camera mainCam = Camera.main;
		if (mainCam != null && mainCam != cam)
		{
			cam.cullingMask = mainCam.cullingMask;
			cam.clearFlags = mainCam.clearFlags;
			cam.backgroundColor = mainCam.backgroundColor;
			cam.nearClipPlane = mainCam.nearClipPlane;
			cam.farClipPlane = mainCam.farClipPlane;

			if (mainCam.enabled)
			{
				m_DisabledMainCamera = mainCam;
				m_DisabledMainCamera.enabled = false;
			}
		}

		cam.targetDisplay = 0;
		cam.gameObject.SetActive(true);
		cam.enabled = true;
		return cam;
	}

	private Camera GetOrCreateDisplay1Camera()
	{
		if (m_Display1CutsceneCamera != null)
		{
			return m_Display1CutsceneCamera;
		}

		if (m_AutoCreatedDisplay1Camera == null)
		{
			GameObject camObj = new GameObject("OpeningCutsceneCamera");
			camObj.transform.SetParent(transform, false);
			m_AutoCreatedDisplay1Camera = camObj.AddComponent<Camera>();
			m_AutoCreatedDisplay1Camera.depth = 10f;
			m_AutoCreatedDisplay1Camera.nearClipPlane = 0.3f;
			m_AutoCreatedDisplay1Camera.farClipPlane = 1000f;
			m_AutoCreatedDisplay1Camera.targetDisplay = 0;
			camObj.SetActive(false);
		}

		return m_AutoCreatedDisplay1Camera;
	}

	private void SaveSpectatorCameraState(Camera spectatorCam)
	{
		m_ActiveSpectatorCamera = spectatorCam;
		if (m_ActiveSpectatorCamera != null)
		{
			m_SavedSpectatorFov = m_ActiveSpectatorCamera.fieldOfView;
			m_HasSavedSpectatorFov = true;
		}
	}

	private void RestoreCameras()
	{
		RestoreDisplay1Camera();

		if (m_ActiveSpectatorCamera != null && m_HasSavedSpectatorFov)
		{
			m_ActiveSpectatorCamera.fieldOfView = m_SavedSpectatorFov;
		}
		m_ActiveSpectatorCamera = null;
		m_HasSavedSpectatorFov = false;
	}

	private void RestoreDisplay1Camera()
	{
		if (m_ReusedMainCamera != null)
		{
			if (m_HasSavedMainCameraState)
			{
				m_ReusedMainCamera.fieldOfView = m_SavedMainCameraFov;
			}

			if (m_ReusedMainCameraBrain != null)
			{
				m_ReusedMainCameraBrain.enabled = m_SavedMainCameraBrainEnabled;
			}

			m_ReusedMainCamera = null;
			m_ReusedMainCameraBrain = null;
			m_HasSavedMainCameraState = false;
			m_ActiveDisplay1Camera = null;
			return;
		}

		if (m_ActiveDisplay1Camera != null)
		{
			m_ActiveDisplay1Camera.enabled = false;
			if (m_ActiveDisplay1Camera == m_AutoCreatedDisplay1Camera)
			{
				m_ActiveDisplay1Camera.gameObject.SetActive(false);
			}
			m_ActiveDisplay1Camera = null;
		}

		if (m_DisabledMainCamera != null)
		{
			m_DisabledMainCamera.enabled = true;
			m_DisabledMainCamera = null;
		}
	}

	private void HideHudCanvases()
	{
		m_HiddenCanvases.Clear();

		if (m_HiddenHudCanvases != null)
		{
			for (int i = 0; i < m_HiddenHudCanvases.Length; i++)
			{
				TryHideCanvasHierarchy(m_HiddenHudCanvases[i]);
			}
		}

		// Inspector未設定でもMatchHudController配下のCanvasを自動的に隠す
		MatchHudController matchHud = FindFirstObjectByType<MatchHudController>();
		if (matchHud != null)
		{
			Canvas hudCanvas = matchHud.GetComponentInParent<Canvas>();
			if (hudCanvas != null && IsSafeHudCanvas(hudCanvas))
			{
				TryHideCanvasHierarchy(hudCanvas);
			}
		}

		if (!m_KeepLocalPlayerHudCanvases)
		{
			GameSceneUIManager.SetHudHidden(GameSceneUIManager.EPlayerHudHideReason.OpeningCutscene, true);

			PlayerController[] players = FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
			for (int i = 0; i < players.Length; i++)
			{
				if (players[i] != null)
				{
					HidePlayerHudCanvases(players[i].gameObject);
				}
			}

			if (NetworkManager.Singleton != null &&
				NetworkManager.Singleton.LocalClient != null &&
				NetworkManager.Singleton.LocalClient.PlayerObject != null)
			{
				HidePlayerHudCanvases(NetworkManager.Singleton.LocalClient.PlayerObject.gameObject);
			}
		}
	}

	private void HandleAnyPlayerNetworkSpawned(PlayerController player)
	{
		if (!m_IsPlaying || m_KeepLocalPlayerHudCanvases || player == null)
		{
			return;
		}

		HidePlayerHudCanvases(player.gameObject);
	}

	private void HidePlayerHudCanvases(GameObject playerRoot)
	{
		if (playerRoot == null)
		{
			return;
		}

		Canvas[] playerCanvases = playerRoot.GetComponentsInChildren<Canvas>(true);
		for (int i = 0; i < playerCanvases.Length; i++)
		{
			Canvas canvas = playerCanvases[i];
			if (canvas == null || canvas.GetComponentInChildren<PlayerNamePlate>(true) != null)
			{
				continue;
			}
			TryHideCanvas(canvas);
		}
	}

	private void TryHideCanvasHierarchy(Canvas rootCanvas)
	{
		if (rootCanvas == null)
		{
			return;
		}

		Canvas[] canvases = rootCanvas.GetComponentsInChildren<Canvas>(true);
		for (int i = 0; i < canvases.Length; i++)
		{
			Canvas canvas = canvases[i];
			if (IsSafeHudCanvas(canvas))
			{
				TryHideCanvas(canvas);
			}
		}
	}

	private void TryHideCanvas(Canvas canvas)
	{
		if (canvas == null || !canvas.enabled || m_HiddenCanvases.Contains(canvas))
		{
			return;
		}

		canvas.enabled = false;
		m_HiddenCanvases.Add(canvas);
	}

	private static bool IsSafeHudCanvas(Canvas canvas)
	{
		if (canvas == null)
		{
			return false;
		}

		return canvas.GetComponentInParent<MatchLoadingOverlayController>(true) == null &&
			canvas.GetComponentInParent<InGamePauseMenuController>(true) == null &&
			canvas.GetComponentInParent<StaffInspectionMenuController>(true) == null;
	}

	private void RestoreHudCanvases()
	{
		GameSceneUIManager.SetHudHidden(GameSceneUIManager.EPlayerHudHideReason.OpeningCutscene, false);

		for (int i = 0; i < m_HiddenCanvases.Count; i++)
		{
			if (m_HiddenCanvases[i] != null)
			{
				m_HiddenCanvases[i].enabled = true;
			}
		}
		m_HiddenCanvases.Clear();

		// 観戦モードやリプレイ中など別の非表示理由が残っている場合はプレイヤーHUDの再表示を抑止
		GameSceneUIManager.RefreshVisibility();
	}

	private void BeginFinishSequence()
	{
		bool useWipe = !m_SkipEndWipe && MatchLoadingOverlayController.Instance != null;
		if (!useWipe)
		{
			CompletePlayback();
			return;
		}

		m_IsFinishingWipe = true;
		float wipeDuration = m_EndWipeDuration > 0.01f ? m_EndWipeDuration : m_DefaultEndWipeDuration;
		MatchLoadingOverlayController.Instance.PlayShortWipeBetweenCuts(
			wipeDuration,
			onScreenCovered: () =>
			{
				IsCutsceneActive = false;
				RestoreCameras();
				RestoreHudCanvases();
			},
			onCompleted: () =>
			{
				CompletePlayback();
			});
	}

	private void CompletePlayback()
	{
		Action callback = m_OnCompletedCallback;
		m_OnCompletedCallback = null;
		m_ActiveRunners.Clear();
		m_IsPlaying = false;
		m_IsWaitingReveal = false;
		m_IsFinishingWipe = false;
		IsCutsceneActive = false;

		RestoreCameras();
		RestoreHudCanvases();
		callback?.Invoke();
	}

	private void BindDebugSkipAction()
	{
		if (!Debug.isDebugBuild || m_DebugSkipAction == null || m_DebugSkipAction.action == null)
		{
			return;
		}

		if (m_RuntimeDebugSkipAction == null)
		{
			m_RuntimeDebugSkipAction = m_DebugSkipAction.action.Clone();
		}

		m_RuntimeDebugSkipAction.performed -= HandleDebugSkipActionPerformed;
		m_RuntimeDebugSkipAction.performed += HandleDebugSkipActionPerformed;
		m_RuntimeDebugSkipAction.Enable();
	}

	private void UnbindDebugSkipAction()
	{
		if (m_RuntimeDebugSkipAction == null)
		{
			return;
		}

		m_RuntimeDebugSkipAction.performed -= HandleDebugSkipActionPerformed;
		m_RuntimeDebugSkipAction.Disable();
		m_DebugSkipActionTriggered = false;
	}

	private void DisposeDebugSkipAction()
	{
		UnbindDebugSkipAction();
		if (m_RuntimeDebugSkipAction != null)
		{
			m_RuntimeDebugSkipAction.Dispose();
			m_RuntimeDebugSkipAction = null;
		}
	}

	private void HandleDebugSkipActionPerformed(InputAction.CallbackContext context)
	{
		if (m_IsPlaying)
		{
			m_DebugSkipActionTriggered = true;
		}
	}

	private bool ShouldProcessDebugSkip()
	{
		if (!Debug.isDebugBuild || !m_IsPlaying || m_IsFinishingWipe)
		{
			m_DebugSkipActionTriggered = false;
			return false;
		}

		if ((m_CachedPauseMenu != null && m_CachedPauseMenu.IsMenuOpen) ||
			(m_CachedStaffMenu != null && m_CachedStaffMenu.IsMenuOpen))
		{
			m_DebugSkipActionTriggered = false;
			return false;
		}

		if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && !NetworkManager.Singleton.IsServer)
		{
			m_DebugSkipActionTriggered = false;
			return false;
		}

		return true;
	}

	private bool ConsumeDebugSkipInput()
	{
		if (m_RuntimeDebugSkipAction != null)
		{
			if (!m_DebugSkipActionTriggered)
			{
				return false;
			}

			m_DebugSkipActionTriggered = false;
			return true;
		}

		bool keyboardPressed = Keyboard.current != null &&
			(Keyboard.current.spaceKey.wasPressedThisFrame ||
			Keyboard.current.enterKey.wasPressedThisFrame ||
			Keyboard.current.numpadEnterKey.wasPressedThisFrame);

		bool gamepadPressed = Gamepad.current != null &&
			(Gamepad.current.buttonSouth.wasPressedThisFrame ||
			Gamepad.current.selectButton.wasPressedThisFrame);

		return keyboardPressed || gamepadPressed;
	}

	private void ExecuteDebugSkip()
	{
		if (MatchManager.Instance != null && MatchManager.Instance.IsSpawned)
		{
			if (MatchManager.Instance.MatchState == MatchManager.EMatchState.OpeningCutscene)
			{
				MatchManager.Instance.SkipOpeningCutscene();
			}
			return;
		}

		CompletePlayback();
	}
}
