using System.Collections;
using SoundSystem;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>アクティブシーンの選曲と復帰を担当し、試合シーンでは再生要求を解除します。</summary>
internal sealed class SceneMusicController : MonoBehaviour
{
	private readonly BgmPlayback m_Music = new BgmPlayback();
	private SceneMusicSettings m_Settings;
	private SoundManager m_Manager;
	private Scene m_Scene;

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	private static void Register()
	{
		var root = new GameObject(nameof(SceneMusicController));
		DontDestroyOnLoad(root);
		root.AddComponent<SceneMusicController>();
	}

	private void Awake()
	{
		m_Settings = Resources.Load<SceneMusicSettings>("SceneMusicSettings");
		SceneManager.activeSceneChanged += OnActiveSceneChanged;
	}

	private IEnumerator Start()
	{
		Refresh(SceneManager.GetActiveScene());
		m_Manager = GameSoundBank.GetOrCreateManager();
		// 起動画面の描画を先に行い、音声の準備要求を複数フレームへ分散します。
		yield return null;
		yield return AudioPreloader.PrepareAtStartup(m_Settings);
	}
	private void Update() => m_Music.Ensure(ref m_Manager, null);
	private void OnActiveSceneChanged(Scene previous, Scene next) => Refresh(next);

	private void Refresh(Scene scene)
	{
		if (scene == m_Scene) return;
		m_Scene = scene;
		m_Music.Stop(m_Manager, true);
		var next = scene.name == "GameScene" || m_Settings == null ? null : m_Settings.FindTrack(scene.name);
		m_Music.Select(next, m_Manager);
		m_Music.Ensure(ref m_Manager, null);
	}

	private void OnDestroy()
	{
		SceneManager.activeSceneChanged -= OnActiveSceneChanged;
		m_Music.Stop(m_Manager, false);
	}
}
