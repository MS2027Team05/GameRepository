using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 保存されたリプレイクリップを、表示専用のプレイヤー/ボールアクターとゴールカメラ視点で再生し、
/// 終了後に元のカメラと表示状態へ復帰させるコンポーネント。
/// </summary>
public sealed class ReplayPlayer : MonoBehaviour
{
	private const float m_DefaultGoalCameraFov = 55.0f;
	private const float m_DefaultCameraPositionSmoothTime = 0.15f;
	private const float m_DefaultCameraLookAtSmoothTime = 0.12f;
	private const float m_DefaultPlaybackSpeed = 1.0f;
	private const float m_TeleportSnapDistanceSqr = 100.0f;

	[Header("表示用アクターPrefab設定")]
	[Tooltip("リプレイ中のプレイヤー表示に使用するPrefabです(Assets/Prefabs/LobbyPlayerDisplay.prefab)。")]
	[SerializeField] private LobbyPlayerDisplay m_PlayerActorPrefab;
	[Tooltip("リプレイ中のアニメーション再生に使用する共通カタログです。")]
	[SerializeField] private PlayerAnimationCatalog m_AnimationCatalog;
	[Tooltip("リプレイ中のボール表示に使用する見た目専用Prefabです(任意: 未設定時はシーン内のBallから外観を複製)。")]
	[SerializeField] private GameObject m_BallActorPrefab;

	[Header("カメラ設定")]
	[Tooltip("プレイヤー端末(Display 1)でリプレイ再生に使用するカメラです(任意: 未設定時は自動生成)。")]
	[SerializeField] private Camera m_ReplayCamera;
	[SerializeField] private float m_GoalCameraFov;
	[SerializeField] private float m_CameraPositionSmoothTime;
	[SerializeField] private float m_CameraLookAtSmoothTime;
	[Tooltip("ゴール到達(GoalTime)からカメラの向きを固定するまでの猶予秒数(0以下でゴール瞬間に固定)。")]
	[SerializeField] private float m_PostGoalLookLockDelay;
	[Tooltip("最適アングル自動選定時に視線遮蔽として判定する障害物レイヤーです(0のときは標準レイヤーを使用)。")]
	[SerializeField] private LayerMask m_CameraVisibilityObstacleMask;

	[Header("再生設定")]
	[Tooltip("リプレイの再生倍率です(0以下で等倍1.0)。")]
	[SerializeField] private float m_PlaybackSpeed;

	[Header("終了時ワイプ設定")]
	[Tooltip("ONにするとリプレイ終了時の短いワイプ遷移を省略して即時復帰します。")]
	[SerializeField] private bool m_SkipEndWipe;
	[Tooltip("リプレイ終了時の短いワイプ片道時間(秒、0以下でMatchLoadingOverlayControllerの設定値を使用)。")]
	[SerializeField] private float m_EndWipeDuration;

	[Header("UI非表示設定")]
	[Tooltip("リプレイ再生中に追加で非表示にするCanvas(任意: プレイヤーUIはGameSceneUIManager側で自動連動)。")]
	[SerializeField] private Canvas[] m_AdditionalHiddenCanvases;

	/// <summary>
	/// シーン内でリプレイ再生中かどうかを取得します。
	/// </summary>
	public static bool IsReplayActive { get; private set; }

	private int m_SoundCursor;
	private SoundSystem.SoundHandle m_ReplayLoop;
	private readonly List<(SoundSystem.SoundHandle handle, float end)> m_TimedLoops = new List<(SoundSystem.SoundHandle, float)>();
	private readonly List<SoundSystem.SoundHandle> m_ReplayShots = new List<SoundSystem.SoundHandle>();
	private readonly List<AudioListener> m_PreviousEars = new List<AudioListener>();
	private MatchSoundController m_MatchAudio;
	private AudioListener m_ReplayEar;

	public bool IsPlaying => m_IsPlaying;

	private readonly LobbyPlayerDisplay[] m_PlayerActors = new LobbyPlayerDisplay[ReplayFrameSlot.m_MaxPlayers];
	private readonly ulong[] m_ActorClientIds = new ulong[ReplayFrameSlot.m_MaxPlayers];
	private readonly List<Renderer> m_HiddenRenderers = new List<Renderer>(64);
	private readonly List<Canvas> m_HiddenCanvases = new List<Canvas>(16);
	private readonly List<Behaviour> m_HiddenVisualBehaviours = new List<Behaviour>(16);
	private readonly List<Transform> m_AnchorCandidateBuffer = new List<Transform>(8);

	private GameObject m_ActorRoot;
	private GameObject m_BallActorInstance;
	private TrailLightningBolt[] m_BallTrailBolts;
	private Camera m_AutoCreatedReplayCamera;
	private Camera m_ActiveDisplay1Camera;
	private Camera m_DisabledMainCamera;
	private GameObject m_TempGoalAnchorObject;

	private SpectatorCameraDirector m_CachedSpectatorDirector;
	private BallController m_CachedRealBall;
	private GoalController[] m_CachedGoalControllers;
	private PlayerAnimationCatalog m_ResolvedAnimationCatalog;

	private ReplayClipData m_CurrentClip;
	private Action m_OnCompletedCallback;
	private Transform m_ActiveGoalAnchor;
	private bool m_IsPlaying;
	private bool m_IsFinishingWipe;
	private bool m_IsPostMatchReplay;
	private bool m_HasTriggeredGoalEffect;
	private bool m_IsLookRotationLocked;
	private float m_PlaybackTime;
	private int m_FrameCursor;
	private Vector3 m_CameraVelocity;
	private Vector3 m_LookAtVelocity;
	private Vector3 m_SmoothedLookAtPoint;

	private void Awake()
	{
		IsReplayActive = false;
	}

	private void OnDisable()
	{
		if (m_IsPlaying)
		{
			Stop();
		}
	}

	private void OnDestroy()
	{
		if (m_IsPlaying)
		{
			Stop();
		}

		if (m_ReplayEar != null) Destroy(m_ReplayEar.gameObject);

		if (m_TempGoalAnchorObject != null)
		{
			Destroy(m_TempGoalAnchorObject);
			m_TempGoalAnchorObject = null;
		}
	}

	/// <summary>
	/// 指定されたクリップの再生を開始します。
	/// </summary>
	public bool Play(ReplayClipData clip, Action onCompleted = null, bool isPostMatchReplay = false) =>
		Play(clip, onCompleted, isPostMatchReplay, GetComponent<MatchSoundController>());

	internal bool Play(ReplayClipData clip, Action onCompleted, bool isPostMatchReplay, MatchSoundController matchAudio)
	{
		if (clip == null || !clip.IsValid)
		{
			return false;
		}

		if (m_IsPlaying)
		{
			Stop();
		}

		EnsureActorsPrepared();
		if (m_BallActorInstance == null)
		{
			return false;
		}

		m_MatchAudio = matchAudio;
		m_CurrentClip = clip;
		m_OnCompletedCallback = onCompleted;
		m_PlaybackTime = 0f;
		m_FrameCursor = 0;
		m_IsPlaying = true;
		m_IsFinishingWipe = false;
		m_IsPostMatchReplay = isPostMatchReplay;
		m_HasTriggeredGoalEffect = false;
		m_IsLookRotationLocked = false;
		IsReplayActive = true;
		GameSceneUIManager.SetHudHidden(GameSceneUIManager.EPlayerHudHideReason.Replay, true);

		HideRealWorldVisuals();
		SetupActorsForClip(clip);
		ApplyFrameAtIndex(0);
		ActivateReplayCameras(clip.ScoringTeam);
		m_SoundCursor = 0;
		// 聞く位置をリプレイのボールに合わせ、遠景カメラでもプレー付近の音を拾います。
		if (m_ReplayEar == null)
		{
			var ear = new GameObject("ReplayListener");
			ear.SetActive(false);
			ear.transform.SetParent(transform, false);
			m_ReplayEar = ear.AddComponent<AudioListener>();
		}
		UpdateReplayEar();
		foreach (var ear in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
		{
			if (!ear.isActiveAndEnabled) continue;
			m_PreviousEars.Add(ear);
			ear.enabled = false;
		}
		m_ReplayEar.gameObject.SetActive(true);
		if (m_MatchAudio != null)
		{
			m_ReplayLoop = m_MatchAudio.StartReplayLoop(m_BallActorInstance.transform);
			m_MatchAudio.StartReplayMusic();
		}

		return true;
	}

	/// <summary>
	/// 再生を即時停止し、元のゲーム画面・カメラ・表示状態へ復帰させます。
	/// 必要に応じて進行中または待機中のワイプオーバーレイも解除します。
	/// </summary>
	public void Stop(bool clearPendingOverlay = false) => StopPlayback(false, clearPendingOverlay);

	private void StopPlayback(bool fadeShots, bool clearPendingOverlay = false)
	{
		if (!m_IsPlaying)
		{
			return;
		}

		m_IsPlaying = false;
		m_IsFinishingWipe = false;
		m_IsPostMatchReplay = false;
		m_HasTriggeredGoalEffect = false;
		m_IsLookRotationLocked = false;
		IsReplayActive = false;
		m_CurrentClip = null;
		m_OnCompletedCallback = null;

		if (m_ReplayEar != null) m_ReplayEar.gameObject.SetActive(false);
		foreach (var ear in m_PreviousEars)
		{
			if (ear != null) ear.enabled = true;
		}
		m_PreviousEars.Clear();
		m_MatchAudio?.StopReplayMusic();
		m_MatchAudio?.SetWindTarget(null);
		m_MatchAudio = null;
		var manager = SoundSystem.SoundManager.Instance;
		if (manager != null)
		{
			manager.Stop(m_ReplayLoop);
			foreach (var loop in m_TimedLoops) manager.Stop(loop.handle);
			foreach (var handle in m_ReplayShots)
			{
				// 最後のフレームの音にも短い余韻を残し、中断時はその場で止めます。
				if (fadeShots) manager.FadeOut(handle, 0.12f);
				else manager.Stop(handle);
			}
		}
		m_ReplayShots.Clear();
		m_TimedLoops.Clear();
		StopReplayGoalEffects();
		RestoreCameras();
		DeactivateActors();
		RestoreRealWorldVisuals();
		GameSceneUIManager.SetHudHidden(GameSceneUIManager.EPlayerHudHideReason.Replay, false);

		if (clearPendingOverlay)
		{
			MatchLoadingOverlayController.Instance?.HideImmediate();
		}
	}

	private void Update()
	{
		if (!m_IsPlaying || m_CurrentClip == null || m_IsFinishingWipe)
		{
			return;
		}

		float speed = m_PlaybackSpeed > 0.01f ? m_PlaybackSpeed : m_DefaultPlaybackSpeed;
		m_PlaybackTime += Time.deltaTime * speed;
		UpdateReplayAudio(speed);

		if (m_PlaybackTime >= m_CurrentClip.Duration)
		{
			ApplyFrameAtIndex(m_CurrentClip.FrameCount - 1);
			CompletePlayback();
			return;
		}

		while (m_FrameCursor + 1 < m_CurrentClip.FrameCount - 1 &&
			m_CurrentClip.GetFrame(m_FrameCursor + 1).m_Time < m_PlaybackTime)
		{
			m_FrameCursor++;
		}

		ReplayFrameSlot frameA = m_CurrentClip.GetFrame(m_FrameCursor);
		ReplayFrameSlot frameB = m_CurrentClip.GetFrame(Mathf.Min(m_FrameCursor + 1, m_CurrentClip.FrameCount - 1));
		float t = Mathf.InverseLerp(frameA.m_Time, frameB.m_Time, m_PlaybackTime);

		ApplyInterpolatedFrame(frameA, frameB, t);
		UpdateReplayCamera();
		UpdateReplayEar();

		if (!m_HasTriggeredGoalEffect && m_PlaybackTime >= m_CurrentClip.GoalTime)
		{
			m_HasTriggeredGoalEffect = true;
			TriggerReplayGoalEffect(m_CurrentClip.ScoringTeam);
		}
	}

	/// <summary>
	/// 映像の再生時刻まで音を進めます。早送りで複数の合図をまたいでも順番に処理します。
	/// </summary>
	/// <remarks>リプレイ曲の音量を更新し、終了時刻に達したループを返してから、記録済みのSEと得点音を再生します。</remarks>
	private void UpdateReplayAudio(float speed)
	{
		m_MatchAudio?.UpdateReplayMusic(m_PlaybackTime, m_CurrentClip.Duration, speed * Time.timeScale);
		var soundManager = SoundSystem.SoundManager.Instance;
		for (int i = m_TimedLoops.Count - 1; i >= 0; i--)
		{
			if (m_PlaybackTime < m_TimedLoops[i].end) continue;
			soundManager?.Stop(m_TimedLoops[i].handle);
			m_TimedLoops.RemoveAt(i);
		}
		while (m_SoundCursor < m_CurrentClip.Sounds.Count && m_CurrentClip.Sounds[m_SoundCursor].m_Time <= m_PlaybackTime)
		{
			var sound = m_CurrentClip.Sounds[m_SoundCursor++];
			if (soundManager == null || !GameSoundBank.AllowsReplay(sound.m_Cue)) continue;
			if (sound.m_LoopHandle.IsValid && m_PlaybackTime >= sound.m_EndTime) continue;
			var handle = soundManager.ReplayShot(sound.m_Data, sound.m_Is2D ? (Vector3?)null : sound.m_Position, sound.m_Clip, sound.m_Pitch, sound.m_ClipGain, sound.m_VolumeScale);
			if (sound.m_LoopHandle.IsValid) m_TimedLoops.Add((handle, sound.m_EndTime));
			else m_ReplayShots.Add(handle);
		}
		if (!m_HasTriggeredGoalEffect && m_PlaybackTime >= m_CurrentClip.GoalTime && m_MatchAudio != null)
		{
			m_ReplayShots.Add(m_MatchAudio.PlayReplayGoal());
		}
	}

	private void UpdateReplayEar()
	{
		Camera camera = m_ActiveDisplay1Camera != null ? m_ActiveDisplay1Camera : SpectatorDisplayManager.ActiveSpectatorCamera;
		m_ReplayEar.transform.SetPositionAndRotation(m_BallActorInstance.transform.position,
			camera != null ? camera.transform.rotation : Quaternion.identity);
	}

	private void CompletePlayback()
	{
		bool useWipe = !m_SkipEndWipe && MatchLoadingOverlayController.Instance != null;
		if (!useWipe)
		{
			Action immediateCallback = m_OnCompletedCallback;
			StopPlayback(true, false);
			immediateCallback?.Invoke();
			return;
		}

		m_IsFinishingWipe = true;
		float wipeDuration = m_EndWipeDuration > 0.01f ? m_EndWipeDuration : -1f;

		if (m_IsPostMatchReplay)
		{
			Action postMatchCallback = m_OnCompletedCallback;
			MatchLoadingOverlayController.Instance.PlayShortWipeBetweenCuts(
				wipeDuration,
				onScreenCovered: () =>
				{
					StopPlayback(true, false);
				},
				onCompleted: () =>
				{
					postMatchCallback?.Invoke();
				});
			return;
		}

		MatchLoadingOverlayController.Instance.PlayShortWipeOut(
			wipeDuration,
			onScreenCovered: () =>
			{
				Action callback = m_OnCompletedCallback;
				StopPlayback(true, false);
				callback?.Invoke();
			},
			waitUntilMatchRestart: true);
	}

	private void EnsureActorsPrepared()
	{
		if (m_ActorRoot == null)
		{
			m_ActorRoot = new GameObject("ReplayActorsRoot");
			m_ActorRoot.transform.SetParent(transform, false);
		}

		if (m_PlayerActorPrefab == null)
		{
#if UNITY_EDITOR
			m_PlayerActorPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<LobbyPlayerDisplay>("Assets/Prefabs/LobbyPlayerDisplay.prefab");
#endif
		}

		ResolveAnimationCatalog();

		if (m_PlayerActorPrefab != null)
		{
			for (int i = 0; i < m_PlayerActors.Length; i++)
			{
				if (m_PlayerActors[i] != null)
				{
					continue;
				}

				LobbyPlayerDisplay actor = Instantiate(m_PlayerActorPrefab, m_ActorRoot.transform);
				actor.name = $"ReplayPlayerActor_{i}";
				actor.gameObject.SetActive(false);
				m_PlayerActors[i] = actor;
			}
		}

		if (m_BallActorInstance == null)
		{
			m_BallActorInstance = CreateVisualBallActor();
			if (m_BallActorInstance != null)
			{
				m_BallActorInstance.SetActive(false);
				m_BallTrailBolts = m_BallActorInstance.GetComponentsInChildren<TrailLightningBolt>(true);
			}
		}
	}

	private GameObject CreateVisualBallActor()
	{
		if (m_BallActorPrefab != null)
		{
			GameObject instance = Instantiate(m_BallActorPrefab, m_ActorRoot.transform);
			instance.name = "ReplayBallActor";
			StripNonVisualComponents(instance);
			return instance;
		}

		if (m_CachedRealBall == null)
		{
			m_CachedRealBall = FindFirstObjectByType<BallController>();
		}

		GameObject ballRoot = new GameObject("ReplayBallActor");
		ballRoot.transform.SetParent(m_ActorRoot.transform, false);

		if (m_CachedRealBall != null)
		{
			ballRoot.transform.localScale = m_CachedRealBall.transform.localScale;
			bool clonedAnyVisual = false;

			Transform visualTransform = m_CachedRealBall.VisualTransform;
			if (visualTransform != null && visualTransform != m_CachedRealBall.transform)
			{
				GameObject visualChild = Instantiate(visualTransform.gameObject, ballRoot.transform, false);
				visualChild.name = visualTransform.name;
				visualChild.transform.localPosition = m_CachedRealBall.VisualDefaultLocalPosition;
				visualChild.transform.localRotation = m_CachedRealBall.VisualDefaultLocalRotation;
				visualChild.transform.localScale = m_CachedRealBall.VisualDefaultLocalScale;
				StripNonVisualComponents(visualChild);
				clonedAnyVisual = true;
			}
			else
			{
				for (int i = 0; i < m_CachedRealBall.transform.childCount; i++)
				{
					Transform child = m_CachedRealBall.transform.GetChild(i);
					if (child == null)
					{
						continue;
					}

					// 当たり判定センサー以外の描画用・エフェクト用子階層を複製します。
					if (child.GetComponent<Renderer>() == null &&
						child.GetComponentInChildren<Renderer>(true) == null &&
						child.GetComponentInChildren<ALightningBolt>(true) == null)
					{
						continue;
					}

					GameObject visualChild = Instantiate(child.gameObject, ballRoot.transform, false);
					visualChild.name = child.name;
					StripNonVisualComponents(visualChild);
					clonedAnyVisual = true;
				}
			}

			if (clonedAnyVisual)
			{
				return ballRoot;
			}
		}

		// フォールバック: シーン上にボールが見つからない場合の基本球体生成
		GameObject fallbackSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
		fallbackSphere.name = "FallbackBallMesh";
		fallbackSphere.transform.SetParent(ballRoot.transform, false);
		Collider fallbackCol = fallbackSphere.GetComponent<Collider>();
		if (fallbackCol != null)
		{
			Destroy(fallbackCol);
		}
		return ballRoot;
	}

	private static void StripNonVisualComponents(GameObject root)
	{
		// ALightningBoltが実行時に生成したコンテナを複製した場合は、孤立残存を防ぐため破棄します。
		Transform[] childTransforms = root.GetComponentsInChildren<Transform>(true);
		for (int i = 0; i < childTransforms.Length; i++)
		{
			Transform child = childTransforms[i];
			if (child == null || child == root.transform)
			{
				continue;
			}

			if (child.name == "LightningBolt" || child.name == "LightningPrefabEffect")
			{
				child.gameObject.SetActive(false);
				Destroy(child.gameObject);
			}
		}

		MonoBehaviour[] scripts = root.GetComponentsInChildren<MonoBehaviour>(true);
		for (int i = 0; i < scripts.Length; i++)
		{
			MonoBehaviour script = scripts[i];
			if (script == null)
			{
				continue;
			}

			if (script is ALightningBolt)
			{
				continue;
			}

			if (script is BallController || script is BallPhysicsController ||
				script is BallDebugRespawner || script is BallSpectatorHighlight ||
				script is Unity.Netcode.NetworkBehaviour)
			{
				Destroy(script);
			}
		}

		Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
		for (int i = 0; i < colliders.Length; i++)
		{
			if (colliders[i] != null)
			{
				Destroy(colliders[i]);
			}
		}

		Rigidbody[] bodies = root.GetComponentsInChildren<Rigidbody>(true);
		for (int i = 0; i < bodies.Length; i++)
		{
			if (bodies[i] != null)
			{
				Destroy(bodies[i]);
			}
		}
	}

	private void SetupActorsForClip(ReplayClipData clip)
	{
		for (int i = 0; i < m_ActorClientIds.Length; i++)
		{
			m_ActorClientIds[i] = ulong.MaxValue;
			if (m_PlayerActors[i] != null)
			{
				m_PlayerActors[i].ResetAnimationState();
				m_PlayerActors[i].gameObject.SetActive(false);
			}
		}

		int count = Mathf.Min(clip.PlayerMetaCount, m_PlayerActors.Length);
		for (int i = 0; i < count; i++)
		{
			ReplayPlayerMeta meta = clip.GetPlayerMeta(i);
			LobbyPlayerDisplay actor = m_PlayerActors[i];
			if (!meta.m_IsValid || actor == null)
			{
				continue;
			}

			m_ActorClientIds[i] = meta.m_ClientId;
			actor.gameObject.SetActive(true);
			Color teamColor = GetTeamDisplayColor(meta.m_Team);
			actor.ApplyPlayerData(meta.ToLobbyPlayerData(), teamColor);
			actor.ResetAnimationState();
		}

		if (m_BallActorInstance != null)
		{
			m_BallActorInstance.SetActive(true);
		}
	}

	private void DeactivateActors()
	{
		for (int i = 0; i < m_PlayerActors.Length; i++)
		{
			if (m_PlayerActors[i] != null)
			{
				m_PlayerActors[i].SetBillboardCameraOverride(null);
				m_PlayerActors[i].ResetAnimationState();
				m_PlayerActors[i].gameObject.SetActive(false);
			}
			m_ActorClientIds[i] = ulong.MaxValue;
		}

		if (m_BallActorInstance != null)
		{
			SetBallTrailEnabled(false);
			m_BallActorInstance.SetActive(false);
		}
	}

	private void ApplyFrameAtIndex(int frameIndex)
	{
		if (m_CurrentClip == null || frameIndex < 0 || frameIndex >= m_CurrentClip.FrameCount)
		{
			return;
		}

		ReplayFrameSlot frame = m_CurrentClip.GetFrame(frameIndex);
		ApplyInterpolatedFrame(frame, frame, 0f);
	}

	private void ApplyInterpolatedFrame(ReplayFrameSlot frameA, ReplayFrameSlot frameB, float t)
	{
		if (m_BallActorInstance != null && frameA.m_Ball.m_IsValid)
		{
			if (frameB.m_Ball.m_IsValid)
			{
				Vector3 diff = frameB.m_Ball.m_Position - frameA.m_Ball.m_Position;
				if (diff.sqrMagnitude > m_TeleportSnapDistanceSqr)
				{
					m_BallActorInstance.transform.SetPositionAndRotation(frameB.m_Ball.m_Position, frameB.m_Ball.m_Rotation);
				}
				else
				{
					m_BallActorInstance.transform.SetPositionAndRotation(
						Vector3.Lerp(frameA.m_Ball.m_Position, frameB.m_Ball.m_Position, t),
						Quaternion.Slerp(frameA.m_Ball.m_Rotation, frameB.m_Ball.m_Rotation, t));
				}
			}
			else
			{
				m_BallActorInstance.transform.SetPositionAndRotation(frameA.m_Ball.m_Position, frameA.m_Ball.m_Rotation);
			}

			bool showTrail = t < 0.5f ? frameA.m_Ball.m_IsShotInFlight : frameB.m_Ball.m_IsShotInFlight;
			SetBallTrailEnabled(showTrail);
			float interval = frameB.m_Time - frameA.m_Time;
			Vector3 travel = frameB.m_Ball.m_Position - frameA.m_Ball.m_Position;
			float speed = frameB.m_Ball.m_IsValid && interval > 0f && travel.sqrMagnitude <= m_TeleportSnapDistanceSqr ? travel.magnitude / interval : 0f;
			m_MatchAudio?.SetWindTarget(showTrail ? m_BallActorInstance.transform : null, speed);
		}
		else m_MatchAudio?.SetWindTarget(null);

		for (int actorIndex = 0; actorIndex < m_PlayerActors.Length; actorIndex++)
		{
			LobbyPlayerDisplay actor = m_PlayerActors[actorIndex];
			ulong clientId = m_ActorClientIds[actorIndex];
			if (actor == null || clientId == ulong.MaxValue)
			{
				continue;
			}

			if (!TryFindPlayerPose(frameA, clientId, out ReplayPlayerPose poseA))
			{
				if (actor.gameObject.activeSelf)
				{
					actor.gameObject.SetActive(false);
				}
				continue;
			}

			if (!actor.gameObject.activeSelf)
			{
				actor.gameObject.SetActive(true);
			}

			if (TryFindPlayerPose(frameB, clientId, out ReplayPlayerPose poseB))
			{
				Vector3 diff = poseB.m_Position - poseA.m_Position;
				if (diff.sqrMagnitude > m_TeleportSnapDistanceSqr)
				{
					actor.transform.SetPositionAndRotation(poseB.m_Position, poseB.m_Rotation);
				}
				else
				{
					actor.transform.SetPositionAndRotation(
						Vector3.Lerp(poseA.m_Position, poseB.m_Position, t),
						Quaternion.Slerp(poseA.m_Rotation, poseB.m_Rotation, t));
				}

				ApplyPlayerAnimation(actor, in poseA, in poseB, t, frameA.m_Time, frameB.m_Time);
			}
			else
			{
				actor.transform.SetPositionAndRotation(poseA.m_Position, poseA.m_Rotation);
				ApplyPlayerAnimation(actor, in poseA, in poseA, 0f, frameA.m_Time, frameA.m_Time);
			}
		}
	}

	private void ApplyPlayerAnimation(
		LobbyPlayerDisplay actor,
		in ReplayPlayerPose poseA,
		in ReplayPlayerPose poseB,
		float t,
		float frameTimeA,
		float frameTimeB)
	{
		PlayerAnimationCatalog catalog = ResolveAnimationCatalog();
		if (catalog != null && TryBuildInterpolatedSnapshot(
			in poseA.m_Animation,
			in poseB.m_Animation,
			t,
			frameTimeA,
			frameTimeB,
			out ReplayPlayerAnimationSnapshot snapshot))
		{
			actor.ApplyReplayAnimation(in snapshot, catalog);
			return;
		}

		bool isMoving = t < 0.5f ? poseA.m_IsMoving : poseB.m_IsMoving;
		actor.SetMovingAnimation(isMoving);
	}

	private static bool TryBuildInterpolatedSnapshot(
		in ReplayPlayerAnimationSnapshot animA,
		in ReplayPlayerAnimationSnapshot animB,
		float t,
		float frameTimeA,
		float frameTimeB,
		out ReplayPlayerAnimationSnapshot result)
	{
		if (animA.m_IsValid && animB.m_IsValid)
		{
			double frameInterval = Math.Max(0d, (double)(frameTimeB - frameTimeA));
			bool useA = t < 0.5f;
			result = useA ? animA : animB;
			result.m_SampleTime = useA
				? animA.m_SampleTime + frameInterval * t
				: animB.m_SampleTime - frameInterval * (1f - t);
			result.m_AimBlendInput = Vector2.Lerp(animA.m_AimBlendInput, animB.m_AimBlendInput, t);
			return true;
		}

		if (animA.m_IsValid)
		{
			result = animA;
			return true;
		}

		if (animB.m_IsValid)
		{
			result = animB;
			return true;
		}

		result = default;
		return false;
	}

	private PlayerAnimationCatalog ResolveAnimationCatalog()
	{
		if (m_AnimationCatalog != null)
		{
			return m_AnimationCatalog;
		}

		if (m_ResolvedAnimationCatalog != null)
		{
			return m_ResolvedAnimationCatalog;
		}

		PlayerAnimationController animationController = FindFirstObjectByType<PlayerAnimationController>();
		if (animationController != null && animationController.AnimationCatalog != null)
		{
			m_ResolvedAnimationCatalog = animationController.AnimationCatalog;
			return m_ResolvedAnimationCatalog;
		}

#if UNITY_EDITOR
		m_ResolvedAnimationCatalog = UnityEditor.AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
#endif
		return m_ResolvedAnimationCatalog;
	}

	private void SetBallTrailEnabled(bool enabled)
	{
		if (m_BallTrailBolts == null)
		{
			return;
		}

		for (int i = 0; i < m_BallTrailBolts.Length; i++)
		{
			if (m_BallTrailBolts[i] != null && m_BallTrailBolts[i].enabled != enabled)
			{
				m_BallTrailBolts[i].enabled = enabled;
			}
		}
	}

	private static bool TryFindPlayerPose(ReplayFrameSlot frame, ulong clientId, out ReplayPlayerPose pose)
	{
		int count = Mathf.Min(frame.m_PlayerCount, ReplayFrameSlot.m_MaxPlayers);
		for (int i = 0; i < count; i++)
		{
			if (frame.m_Players[i].m_IsActive && frame.m_Players[i].m_ClientId == clientId)
			{
				pose = frame.m_Players[i];
				return true;
			}
		}

		pose = default;
		return false;
	}

	private void HideRealWorldVisuals()
	{
		m_HiddenRenderers.Clear();
		m_HiddenCanvases.Clear();
		m_HiddenVisualBehaviours.Clear();

		PlayerNetworkProfile[] profiles = FindObjectsByType<PlayerNetworkProfile>(FindObjectsSortMode.None);
		for (int i = 0; i < profiles.Length; i++)
		{
			if (profiles[i] == null)
			{
				continue;
			}

			HideHierarchyVisuals(profiles[i].transform);
		}

		if (m_CachedRealBall == null)
		{
			m_CachedRealBall = FindFirstObjectByType<BallController>();
		}

		if (m_CachedRealBall != null)
		{
			HideHierarchyVisuals(m_CachedRealBall.transform);
			Transform visualTransform = m_CachedRealBall.VisualTransform;
			if (visualTransform != null && !visualTransform.IsChildOf(m_CachedRealBall.transform))
			{
				HideHierarchyVisuals(visualTransform);
			}
		}

		if (m_AdditionalHiddenCanvases != null)
		{
			for (int i = 0; i < m_AdditionalHiddenCanvases.Length; i++)
			{
				HideCanvasHierarchy(m_AdditionalHiddenCanvases[i]);
			}
		}
	}

	private void HideCanvasHierarchy(Canvas rootCanvas)
	{
		if (rootCanvas == null)
		{
			return;
		}

		Canvas[] canvases = rootCanvas.GetComponentsInChildren<Canvas>(true);
		for (int i = 0; i < canvases.Length; i++)
		{
			Canvas canvas = canvases[i];
			if (canvas != null && canvas.enabled && !m_HiddenCanvases.Contains(canvas))
			{
				canvas.enabled = false;
				m_HiddenCanvases.Add(canvas);
			}
		}
	}

	private void HideHierarchyVisuals(Transform root)
	{
		// 独自にLineRendererやParticleを出し入れするエフェクト制御は、コンポーネント単位で停止・復元します。
		PlayerRecoveryEffectController[] recoveryEffects = root.GetComponentsInChildren<PlayerRecoveryEffectController>(true);
		for (int i = 0; i < recoveryEffects.Length; i++)
		{
			PlayerRecoveryEffectController effect = recoveryEffects[i];
			if (effect != null && effect.enabled)
			{
				effect.StopAll();
				effect.enabled = false;
				m_HiddenVisualBehaviours.Add(effect);
			}
		}

		ALightningBolt[] bolts = root.GetComponentsInChildren<ALightningBolt>(true);
		for (int i = 0; i < bolts.Length; i++)
		{
			ALightningBolt bolt = bolts[i];
			if (bolt != null && bolt.enabled)
			{
				bolt.enabled = false;
				m_HiddenVisualBehaviours.Add(bolt);
			}
		}

		Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
		for (int i = 0; i < renderers.Length; i++)
		{
			Renderer renderer = renderers[i];
			if (renderer == null || !renderer.enabled)
			{
				continue;
			}

			if (renderer.GetComponentInParent<PlayerRecoveryEffectController>(true) != null ||
				IsLightningRuntimeRenderer(renderer))
			{
				continue;
			}

			renderer.enabled = false;
			m_HiddenRenderers.Add(renderer);
		}

		Canvas[] canvases = root.GetComponentsInChildren<Canvas>(true);
		for (int i = 0; i < canvases.Length; i++)
		{
			Canvas canvas = canvases[i];
			if (canvas != null && canvas.enabled)
			{
				canvas.enabled = false;
				m_HiddenCanvases.Add(canvas);
			}
		}
	}

	private static bool IsLightningRuntimeRenderer(Renderer renderer)
	{
		if (renderer == null)
		{
			return false;
		}

		Transform current = renderer.transform;
		while (current != null)
		{
			if (current.name == "LightningBolt" || current.name == "LightningPrefabEffect")
			{
				return true;
			}

			current = current.parent;
		}

		return false;
	}

	private void TriggerReplayGoalEffect(ETeamType scoringTeam)
	{
		if (scoringTeam != ETeamType.Red && scoringTeam != ETeamType.Blue)
		{
			return;
		}

		EnsureGoalControllersCached();
		for (int i = 0; i < m_CachedGoalControllers.Length; i++)
		{
			GoalController goal = m_CachedGoalControllers[i];
			if (goal != null && goal.ScoringTeam == scoringTeam)
			{
				goal.PlayReplayGoalEffect();
			}
		}
	}

	private void StopReplayGoalEffects()
	{
		if (m_CachedGoalControllers == null)
		{
			return;
		}

		for (int i = 0; i < m_CachedGoalControllers.Length; i++)
		{
			if (m_CachedGoalControllers[i] != null)
			{
				m_CachedGoalControllers[i].StopReplayGoalEffect();
			}
		}
	}

	private void EnsureGoalControllersCached()
	{
		if (m_CachedGoalControllers == null || m_CachedGoalControllers.Length == 0)
		{
			m_CachedGoalControllers = FindObjectsByType<GoalController>(FindObjectsSortMode.None);
		}
	}

	private void RestoreRealWorldVisuals()
	{
		for (int i = 0; i < m_HiddenRenderers.Count; i++)
		{
			if (m_HiddenRenderers[i] != null)
			{
				m_HiddenRenderers[i].enabled = true;
			}
		}
		m_HiddenRenderers.Clear();

		for (int i = 0; i < m_HiddenCanvases.Count; i++)
		{
			if (m_HiddenCanvases[i] != null)
			{
				m_HiddenCanvases[i].enabled = true;
			}
		}
		m_HiddenCanvases.Clear();

		for (int i = 0; i < m_HiddenVisualBehaviours.Count; i++)
		{
			if (m_HiddenVisualBehaviours[i] != null)
			{
				m_HiddenVisualBehaviours[i].enabled = true;
			}
		}
		m_HiddenVisualBehaviours.Clear();
	}

	private void ActivateReplayCameras(ETeamType scoringTeam)
	{
		if (m_CachedSpectatorDirector == null)
		{
			m_CachedSpectatorDirector = FindFirstObjectByType<SpectatorCameraDirector>();
		}

		m_ActiveGoalAnchor = ResolveGoalAnchor(scoringTeam, m_CurrentClip);
		m_IsLookRotationLocked = false;
		m_CameraVelocity = Vector3.zero;
		m_LookAtVelocity = Vector3.zero;

		if (m_CachedSpectatorDirector != null)
		{
			m_CachedSpectatorDirector.SetReplayOverride(
				true,
				scoringTeam,
				m_BallActorInstance != null ? m_BallActorInstance.transform : null,
				m_ActiveGoalAnchor);
		}

		if (SpectatorDisplayManager.IsDisplay1Spectator)
		{
			m_ActiveDisplay1Camera = null;
			SetActorsBillboardCamera(SpectatorDisplayManager.ActiveSpectatorCamera);
			return;
		}

		Camera display1Camera = GetOrCreateDisplay1ReplayCamera();
		m_ActiveDisplay1Camera = display1Camera;

		Camera mainCam = Camera.main;
		if (mainCam != null && mainCam != display1Camera)
		{
			if (display1Camera != null)
			{
				display1Camera.cullingMask = mainCam.cullingMask;
			}

			if (mainCam.enabled)
			{
				m_DisabledMainCamera = mainCam;
				m_DisabledMainCamera.enabled = false;
			}
		}

		if (display1Camera != null)
		{
			display1Camera.targetDisplay = 0;
			display1Camera.fieldOfView = GetGoalCameraFov();
			display1Camera.gameObject.SetActive(true);
			display1Camera.enabled = true;

			if (m_ActiveGoalAnchor != null)
			{
				display1Camera.transform.position = m_ActiveGoalAnchor.position;
			}

			Vector3 initialLookAt = m_BallActorInstance != null ? m_BallActorInstance.transform.position : Vector3.zero;
			m_SmoothedLookAtPoint = initialLookAt;
			ApplyLookAtRotation(display1Camera, m_SmoothedLookAtPoint);
		}

		SetActorsBillboardCamera(display1Camera);
	}

	private void UpdateReplayCamera()
	{
		if (m_ActiveDisplay1Camera == null || !m_ActiveDisplay1Camera.enabled)
		{
			return;
		}

		if (m_ActiveGoalAnchor != null)
		{
			float posSmooth = m_CameraPositionSmoothTime > 0.001f
				? m_CameraPositionSmoothTime
				: m_DefaultCameraPositionSmoothTime;

			m_ActiveDisplay1Camera.transform.position = Vector3.SmoothDamp(
				m_ActiveDisplay1Camera.transform.position,
				m_ActiveGoalAnchor.position,
				ref m_CameraVelocity,
				posSmooth);
		}

		if (!m_IsLookRotationLocked && m_CurrentClip != null)
		{
			float lockDelay = m_PostGoalLookLockDelay > 0.0f ? m_PostGoalLookLockDelay : 0.0f;
			if (m_PlaybackTime >= m_CurrentClip.GoalTime + lockDelay)
			{
				LockReplayLookRotation();
			}
		}

		if (m_IsLookRotationLocked)
		{
			return;
		}

		Vector3 targetLookAt = m_BallActorInstance != null ? m_BallActorInstance.transform.position : Vector3.zero;
		Vector3 toTarget = targetLookAt - m_ActiveDisplay1Camera.transform.position;
		float toTargetDistSqr = toTarget.sqrMagnitude;
		// ボールがカメラ直近または真上・真下へ進入した場合も即時に向きを固定して酔いを防ぎます。
		if (toTargetDistSqr < 12.25f || Mathf.Abs(toTarget.normalized.y) > 0.92f)
		{
			LockReplayLookRotation();
			return;
		}

		float lookSmooth = m_CameraLookAtSmoothTime > 0.001f
			? m_CameraLookAtSmoothTime
			: m_DefaultCameraLookAtSmoothTime;

		m_SmoothedLookAtPoint = Vector3.SmoothDamp(
			m_SmoothedLookAtPoint,
			targetLookAt,
			ref m_LookAtVelocity,
			lookSmooth);

		ApplyLookAtRotation(m_ActiveDisplay1Camera, m_SmoothedLookAtPoint);
	}

	private void LockReplayLookRotation()
	{
		if (m_IsLookRotationLocked)
		{
			return;
		}

		m_IsLookRotationLocked = true;
		m_CachedSpectatorDirector?.SetReplayGoalLookLocked(true);
	}

	private void RestoreCameras()
	{
		if (m_CachedSpectatorDirector != null)
		{
			m_CachedSpectatorDirector.SetReplayOverride(false, ETeamType.None, null);
		}

		if (m_ActiveDisplay1Camera != null)
		{
			m_ActiveDisplay1Camera.enabled = false;
			if (m_ActiveDisplay1Camera == m_AutoCreatedReplayCamera)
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

		m_ActiveGoalAnchor = null;
	}

	private Camera GetOrCreateDisplay1ReplayCamera()
	{
		if (m_ReplayCamera != null)
		{
			return m_ReplayCamera;
		}

		if (m_AutoCreatedReplayCamera == null)
		{
			GameObject camObj = new GameObject("ReplayCamera");
			camObj.transform.SetParent(transform, false);
			m_AutoCreatedReplayCamera = camObj.AddComponent<Camera>();
			m_AutoCreatedReplayCamera.depth = 10f;
			m_AutoCreatedReplayCamera.nearClipPlane = 0.3f;
			m_AutoCreatedReplayCamera.farClipPlane = 1000f;
			m_AutoCreatedReplayCamera.targetDisplay = 0;
			camObj.SetActive(false);
		}

		return m_AutoCreatedReplayCamera;
	}

	private Transform ResolveGoalAnchor(ETeamType scoringTeam, ReplayClipData clip)
	{
		m_AnchorCandidateBuffer.Clear();
		CollectReplayAnchorCandidates(scoringTeam, m_AnchorCandidateBuffer);

		if (m_AnchorCandidateBuffer.Count == 1)
		{
			return m_AnchorCandidateBuffer[0];
		}

		if (m_AnchorCandidateBuffer.Count > 1)
		{
			if (clip == null || !clip.IsValid)
			{
				return m_AnchorCandidateBuffer[0];
			}

			Transform bestAnchor = m_AnchorCandidateBuffer[0];
			float bestScore = float.MinValue;
			for (int i = 0; i < m_AnchorCandidateBuffer.Count; i++)
			{
				Transform candidate = m_AnchorCandidateBuffer[i];
				float score = EvaluateGoalAnchorVisibilityScore(candidate, clip);
				if (score > bestScore)
				{
					bestScore = score;
					bestAnchor = candidate;
				}
			}

			return bestAnchor;
		}

		EnsureGoalControllersCached();

		for (int i = 0; i < m_CachedGoalControllers.Length; i++)
		{
			GoalController goal = m_CachedGoalControllers[i];
			if (goal != null && goal.ScoringTeam == scoringTeam)
			{
				if (m_TempGoalAnchorObject == null)
				{
					m_TempGoalAnchorObject = new GameObject("ReplayFallbackGoalAnchor");
				}

				Vector3 anchorPos = goal.transform.position - (goal.transform.forward * 4.0f) + (Vector3.up * 4.0f);
				m_TempGoalAnchorObject.transform.position = anchorPos;
				m_TempGoalAnchorObject.transform.LookAt(goal.transform.position);
				return m_TempGoalAnchorObject.transform;
			}
		}

		return null;
	}

	private void CollectReplayAnchorCandidates(ETeamType scoringTeam, List<Transform> results)
	{
		// ゴールカメラ候補アンカーはSpectatorCameraDirector側の配列を正本として共通参照します。
		if (m_CachedSpectatorDirector != null)
		{
			m_CachedSpectatorDirector.CollectGoalAnchorCandidates(scoringTeam, results);
		}
	}

	private float EvaluateGoalAnchorVisibilityScore(Transform anchor, ReplayClipData clip)
	{
		if (anchor == null || clip == null || clip.FrameCount <= 0)
		{
			return float.MinValue;
		}

		const int sampleCount = 12;
		float windowEnd = Mathf.Min(clip.Duration, clip.GoalTime + 0.1f);
		float windowStart = Mathf.Max(0.0f, windowEnd - 2.0f);
		int obstacleMask = m_CameraVisibilityObstacleMask != 0
			? m_CameraVisibilityObstacleMask.value
			: Physics.DefaultRaycastLayers;

		float totalScore = 0.0f;
		int validSamples = 0;
		int frameCursor = 0;

		for (int s = 0; s < sampleCount; s++)
		{
			float ratio = sampleCount > 1 ? (float)s / (sampleCount - 1) : 1.0f;
			float sampleTime = Mathf.Lerp(windowStart, windowEnd, ratio);

			while (frameCursor + 1 < clip.FrameCount && clip.GetFrame(frameCursor + 1).m_Time <= sampleTime)
			{
				frameCursor++;
			}

			ReplayBallPose ballPose = clip.GetFrame(frameCursor).m_Ball;
			if (!ballPose.m_IsValid)
			{
				continue;
			}

			validSamples++;
			// ゴール直前〜ゴール瞬間の視認性を重視して重み付けします。
			float weight = Mathf.Lerp(0.5f, 1.5f, ratio);
			Vector3 toBall = ballPose.m_Position - anchor.position;
			float dist = toBall.magnitude;

			if (dist < 3.5f)
			{
				totalScore -= 8.0f * weight;
			}
			else if (dist < 6.0f)
			{
				totalScore -= 2.0f * weight;
			}
			else if (dist <= 35.0f)
			{
				totalScore += 1.0f * weight;
			}

			if (dist > 0.01f)
			{
				Vector3 dir = toBall / dist;
				if (Mathf.Abs(dir.y) > 0.90f)
				{
					totalScore -= 6.0f * weight;
				}
			}

			if (Physics.Linecast(anchor.position, ballPose.m_Position, out RaycastHit hit, obstacleMask, QueryTriggerInteraction.Ignore))
			{
				if (hit.collider != null &&
					hit.collider.GetComponentInParent<BallController>() == null &&
					hit.collider.GetComponentInParent<PlayerController>() == null)
				{
					totalScore -= 10.0f * weight;
				}
			}
		}

		return validSamples > 0 ? totalScore : 0.0f;
	}

	private void SetActorsBillboardCamera(Camera cam)
	{
		for (int i = 0; i < m_PlayerActors.Length; i++)
		{
			if (m_PlayerActors[i] != null)
			{
				m_PlayerActors[i].SetBillboardCameraOverride(cam);
			}
		}
	}

	private float GetGoalCameraFov()
	{
		return m_GoalCameraFov > 1.0f ? m_GoalCameraFov : m_DefaultGoalCameraFov;
	}

	private static void ApplyLookAtRotation(Camera cam, Vector3 lookAtPoint)
	{
		if (cam == null)
		{
			return;
		}

		Vector3 lookDir = lookAtPoint - cam.transform.position;
		if (lookDir.sqrMagnitude > 0.001f)
		{
			cam.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
		}
	}

	private static Color GetTeamDisplayColor(ETeamType team)
	{
		return team switch
		{
			ETeamType.Red => new Color(1.0f, 0.4f, 0.4f),
			ETeamType.Blue => new Color(0.4f, 0.6f, 1.0f),
			_ => Color.white
		};
	}
}
