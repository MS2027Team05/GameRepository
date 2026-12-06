using SoundSystem;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>アクティブシーンのBGMを切り替え、試合中のBGM管理とは分離します。</summary>
internal static class SceneMusicController
{
	private static SceneMusicSettings m_Settings;
	private static SoundHandle m_Current;
	private static SoundData m_Track;
	private static Scene m_TrackScene;

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	private static void Register()
	{
		m_Current = default;
		m_Track = null;
		m_TrackScene = default;
		m_Settings = Resources.Load<SceneMusicSettings>("SceneMusicSettings");
		SceneManager.activeSceneChanged -= OnActiveSceneChanged;
		SceneManager.sceneLoaded -= OnSceneLoaded;
		SceneManager.activeSceneChanged += OnActiveSceneChanged;
		SceneManager.sceneLoaded += OnSceneLoaded;
	}

	private static void OnActiveSceneChanged(Scene previous, Scene next) => Refresh(next);
	private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
	{
		if (scene == SceneManager.GetActiveScene()) Refresh(scene);
	}

	private static void Refresh(Scene scene)
	{
		SoundData next = scene.name == "GameScene" || m_Settings == null ? null : m_Settings.FindTrack(scene.name);
		var manager = SoundManager.Instance;
		if (scene == m_TrackScene && next == m_Track && (next == null || (manager != null && manager.IsActive(m_Current)))) return;
		if (next != null) manager = GameSoundBank.GetOrCreateManager();
		var handle = next != null && manager != null ? manager.PlayBgm(next, manager.transform) : default;
		// 曲のないシーンや再生に失敗したシーンでは、旧曲の余韻だけを残します。
		if (!handle.IsValid) manager?.FadeOut(m_Current);
		m_Current = handle;
		m_Track = handle.IsValid ? next : null;
		m_TrackScene = scene;
	}
}
