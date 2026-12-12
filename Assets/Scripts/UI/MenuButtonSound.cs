using System;
using System.Collections;
using SoundSystem;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>メニュー音の再生と、手動シーン遷移前の音声終了待ちを管理します。</summary>
internal static class MenuButtonSound
{
	private static Scene m_LeavingScene;
	private static Scene m_LastClickScene;
	private static int m_LastClickFrame;
	private static SoundHandle m_LastClickAudio;
	private static Scene m_WaitingScene;
	private static Scene m_FadingScene;
	private static Scene m_RemoteScene;
	private static int m_WaitSequence;

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	private static void Register()
	{
		m_LeavingScene = default;
		m_LastClickScene = default;
		m_LastClickFrame = -1;
		m_LastClickAudio = default;
		m_WaitingScene = default;
		m_FadingScene = default;
		m_RemoteScene = default;
		m_WaitSequence = 0;
		SceneManager.activeSceneChanged -= OnActiveSceneChanged;
		SceneManager.activeSceneChanged += OnActiveSceneChanged;
		SceneManager.sceneLoaded -= Bind;
		SceneManager.sceneLoaded += Bind;
	}

	internal static void Play(EGameSound cue, Transform origin)
	{
		if (origin == null) return;
		Scene active = SceneManager.GetActiveScene();
		Scene scene = origin.gameObject.scene;
		if (IsWaiting(active) || active == m_LeavingScene || scene == m_LeavingScene) return;
		if (cue == EGameSound.MenuClick && !AcceptClick(scene)) return;

		var audience = GameSoundBank.Audience(cue);
		// 本人の音は試合用PlayerControllerの生成・所有状態に依存させません。
		if (cue == EGameSound.MenuClick)
		{
			m_LastClickAudio = (audience & ESoundAudience.Self) != 0
				? GameSoundBank.Play(cue, origin) : default;
		}

		var network = Unity.Netcode.NetworkManager.Singleton;
		var player = network != null && network.IsClient ? network.LocalClient?.PlayerObject : null;
		if ((audience & ~ESoundAudience.Self) != 0 && player != null && player.TryGetComponent(out PlayerController controller))
		{
			if (cue == EGameSound.MenuClick) controller.EmitSharedMenuClick(audience);
			else controller.EmitMovementSound(cue);
		}
		else if (cue != EGameSound.MenuClick && (audience & ESoundAudience.Self) != 0)
		{
			GameSoundBank.Play(cue, origin);
		}
	}

	internal static bool IsMusicTransitionPending
	{
		get
		{
			if (!m_FadingScene.IsValid()) return false;
			Scene scene = SceneManager.GetActiveScene();
			return m_FadingScene == scene && (IsWaiting(scene) || scene == m_LeavingScene);
		}
	}

	// SEは指定秒数を上限にし、長い素材だけ末尾を短くフェードします。
	private const float m_ClickFadeSeconds = 0.05f;

	internal static void RunAfterClick(MonoBehaviour owner, Button button, Action transition, bool fadeMusic = true)
	{
		if (button != null) RunAfterClick(owner, button.transform, transition, fadeMusic);
	}

	internal static void RunAfterClick(MonoBehaviour owner, Transform origin, Action transition, bool fadeMusic = true,
		Action started = null, Func<bool> ready = null, Action cancelled = null)
	{
		if (owner == null || origin == null || transition == null || !owner.isActiveAndEnabled) return;
		Scene scene = SceneManager.GetActiveScene();
		if (scene == m_LeavingScene || origin.gameObject.scene == m_LeavingScene || IsWaiting(scene)) return;

		Play(EGameSound.MenuClick, origin);
		SoundManager manager = SoundManager.Instance;
		SoundHandle handle = m_LastClickScene == origin.gameObject.scene && m_LastClickFrame == Time.frameCount
			? m_LastClickAudio : default;
		float clickSeconds = 0f;
		bool truncateClick = false;
		if (manager != null && manager.isActiveAndEnabled)
		{
			if (manager.TryGetOneShotDuration(handle, out float duration))
			{
				clickSeconds = Mathf.Min(duration, manager.SceneExitSeSeconds);
				truncateClick = duration > clickSeconds;
			}
			else manager.Stop(handle);
		}
		else
		{
			manager = null;
		}

		m_WaitingScene = scene;
		int sequence = ++m_WaitSequence;
		double musicSeconds = 0d;
		if (fadeMusic)
		{
			m_FadingScene = scene;
			if (manager != null) musicSeconds = manager.FadeOutMusicForTransition();
		}

		started?.Invoke();
		MonoBehaviour runner = manager != null ? manager : owner;
		runner.StartCoroutine(WaitForAudio(owner, scene, manager, handle, clickSeconds, truncateClick, fadeMusic,
			musicSeconds, sequence, transition, ready, cancelled, false));
	}

	// 同期遷移ではローカル待機を重ねず、共通の事前通知と同時に音を終了させます。
	internal static void RunSharedClick(MonoBehaviour owner, Transform origin, Action transition)
	{
		if (owner == null || origin == null || transition == null || !owner.isActiveAndEnabled) return;
		Scene scene = SceneManager.GetActiveScene();
		if (scene == m_LeavingScene || IsWaiting(scene)) return;
		Play(EGameSound.MenuClick, origin);
		transition();
	}

	internal static double PrepareSharedTransition()
	{
		Scene scene = SceneManager.GetActiveScene();
		m_RemoteScene = scene;
		m_WaitingScene = scene;
		m_FadingScene = scene;
		++m_WaitSequence;
		var manager = SoundManager.Instance;
		if (manager != null)
		{
			manager.SuppressSceneAudio();
			return Math.Max(manager.FadeOutMusicForTransition(), manager.FadeOutSeForTransition());
		}
		return 0d;
	}

	internal static void FinishSharedTransition()
	{
		Scene scene = SceneManager.GetActiveScene();
		m_RemoteScene = scene;
		m_WaitingScene = scene;
		m_FadingScene = scene;
		++m_WaitSequence;
		// ロード処理に入る前に、旧画面の音源を残さないようにします。
		NotifySceneExit();
		var manager = SoundManager.Instance;
		if (manager != null)
		{
			manager.SuppressSceneAudio();
			manager.StopMusicForTransition();
			manager.StopSeForTransition();
		}
	}

	internal static void CancelSharedTransition()
	{
		if (m_LeavingScene == SceneManager.GetActiveScene()) m_LeavingScene = default;
		SoundManager.Instance?.ResumeSceneAudio();
		CancelRemoteTransition();
	}

	internal static void CancelRemoteTransition()
	{
		if (!m_RemoteScene.IsValid()) return;
		Scene scene = m_RemoteScene;
		m_RemoteScene = default;
		if (m_WaitingScene != scene) return;
		++m_WaitSequence;
		m_WaitingScene = default;
		if (m_FadingScene == scene && m_LeavingScene != scene) m_FadingScene = default;
	}

	private static bool IsWaiting(Scene scene) => scene.IsValid() && m_WaitingScene == scene;

	private static bool CanContinue(MonoBehaviour owner, Scene scene, int sequence) =>
		owner != null && owner.isActiveAndEnabled && SceneManager.GetActiveScene() == scene &&
		m_WaitSequence == sequence && scene != m_LeavingScene;

	private static IEnumerator WaitForAudio(MonoBehaviour owner, Scene scene, SoundManager manager,
		SoundHandle handle, float clickSeconds, bool truncateClick, bool fadeMusic, double musicSeconds, int sequence,
		Action transition, Func<bool> ready, Action cancelled, bool keepPending)
	{
		double now = Time.realtimeSinceStartupAsDouble;
		double clickDeadline = now + (truncateClick || manager == null ? clickSeconds : manager.SceneExitSeSeconds);
		double musicDeadline = now + musicSeconds;
		bool hadAudio = manager != null && (manager.IsActive(handle) || (fadeMusic && manager.HasActiveMusic));
		bool clickFading = false;
		bool completed = false;
		try
		{
			while (CanContinue(owner, scene, sequence) && manager != null && manager.isActiveAndEnabled)
			{
				now = Time.realtimeSinceStartupAsDouble;
				if (manager.IsActive(handle))
				{
					if (now >= clickDeadline) manager.Stop(handle);
					else if (truncateClick && !clickFading && clickDeadline - now <= m_ClickFadeSeconds)
					{
						clickFading = true;
						manager.FadeOut(handle, (float)(clickDeadline - now));
					}
				}
				if (fadeMusic && manager.HasActiveMusic && now >= musicDeadline) manager.StopMusicForTransition();
				if (!manager.IsActive(handle) && (!fadeMusic || !manager.HasActiveMusic)) break;
				yield return null;
			}

			if (!CanContinue(owner, scene, sequence)) yield break;
			if (hadAudio && !AudioListener.pause)
			{
				AudioSettings.GetDSPBufferSize(out int bufferLength, out int bufferCount);
				int sampleRate = AudioSettings.outputSampleRate;
				if (sampleRate > 0 && bufferLength > 0 && bufferCount > 0)
				{
					double outputDeadline = Time.realtimeSinceStartupAsDouble + (double)bufferLength * bufferCount / sampleRate;
					while (CanContinue(owner, scene, sequence) && Time.realtimeSinceStartupAsDouble < outputDeadline)
						yield return null;
				}
			}

			while (CanContinue(owner, scene, sequence) && ready != null && !ready()) yield return null;
			if (CanContinue(owner, scene, sequence))
			{
				transition();
				completed = true;
			}
		}
		finally
		{
			if (m_WaitSequence == sequence && !(keepPending && completed))
			{
				m_WaitingScene = default;
				if (scene != m_LeavingScene) m_FadingScene = default;
				if (!completed) cancelled?.Invoke();
			}
		}
	}

	internal static void NotifySceneExit()
	{
		m_LeavingScene = SceneManager.GetActiveScene();
	}

	private static bool AcceptClick(Scene scene)
	{
		if (m_LastClickScene == scene && m_LastClickFrame == Time.frameCount) return false;
		m_LastClickScene = scene;
		m_LastClickFrame = Time.frameCount;
		m_LastClickAudio = default;
		return true;
	}

	private static void OnActiveSceneChanged(Scene previous, Scene next)
	{
		if (m_RemoteScene == previous) CancelRemoteTransition();
	}

	private static void Bind(Scene scene, LoadSceneMode mode)
	{
		foreach (GameObject root in scene.GetRootGameObjects())
		{
			BindControls(root);
		}
	}

	internal static void BindControls(GameObject root)
	{
		foreach (Selectable selectable in root.GetComponentsInChildren<Selectable>(true))
		{
			if (!selectable.TryGetComponent<MenuNavigationSound>(out _))
			{
				selectable.gameObject.AddComponent<MenuNavigationSound>();
				if (selectable is Button button) button.onClick.AddListener(() => Play(EGameSound.MenuClick, button.transform));
			}
		}
	}
}
