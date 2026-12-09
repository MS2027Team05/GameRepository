using UnityEngine;

using UnityEngine.SceneManagement;

namespace SoundSystem
{
	/// <summary>2D音、ワールド座標の音、対象を追う音の再生と停止を受け付ける窓口です。</summary>
	/// <remarks>ルートのGameObjectに配置し、有効なSoundSettingsを割り当ててください。</remarks>
	[DisallowMultipleComponent]
	public sealed class SoundManager : MonoBehaviour
	{
		[Tooltip("Create > Sound > Sound Settingsで作ったアセットを割り当てます。用意する音源の数と上限をここから読み取ります。")]
		[SerializeField] private SoundSettings m_Settings;

		private AudioSourcePool m_Pool;
		private AudioSourcePool m_MusicPool;
		private SePlayer m_SePlayer;
		private BgmPlayer m_BgmPlayer;
		private Scene m_SuppressedScene;
		/// <summary>開発端末で再生を開始したすべての音を、デバッガーの短音履歴に渡します。</summary>
		internal static event System.Action<SoundData, AudioClip, float> VoiceStarted;

		/// <summary>初期化に成功した共通の再生窓口です。</summary>
		public static SoundManager Instance { get; private set; }

		private void Awake()
		{
			if (Instance != null && Instance != this)
			{
				Destroy(this);
				return;
			}

			if (transform.parent != null || m_Settings == null)
			{
				Debug.LogError("SoundManagerはルートに配置し、Sound Settingsを割り当ててください。", this);
				enabled = false;
				return;
			}

			if (!m_Settings.TryValidate(out string error))
			{
				Debug.LogError(error, this);
				enabled = false;
				return;
			}

			m_Pool = new AudioSourcePool(transform, m_Settings.InitialPoolSize, m_Settings.MaxPoolSize);
			// 初回再生と曲の切り替えに音源の生成を重ねないようにします。
			m_MusicPool = new AudioSourcePool(transform, 2, 2);
			m_SePlayer = new SePlayer(m_Pool);
			m_BgmPlayer = new BgmPlayer(m_MusicPool);
			Instance = this;
			DontDestroyOnLoad(gameObject);
			SceneManager.activeSceneChanged += OnActiveSceneChanged;
			SceneManager.sceneUnloaded += FadeOutSceneMusic;
		}

		private void OnActiveSceneChanged(Scene previous, Scene next) => FadeOutSceneMusic(previous);

		private void FadeOutSceneMusic(Scene scene) => m_MusicPool.FadeOutScene(scene);

		/// <summary>距離や向きに左右されない音を再生します。再生できない場合は無効な識別子を返します。</summary>
		public SoundHandle Play2D(SoundData data)
		{
			return StartVoice(data, null, null, false, ESoundLifetime.Persistent, default);
		}

		/// <summary>衝突音などを指定したワールド座標から再生します。発生元が移動しても音はその場に残ります。</summary>
		public SoundHandle PlayAtPosition(SoundData data, Vector3 position)
		{
			return StartVoice(data, position, null, false, ESoundLifetime.Persistent, default);
		}

		/// <summary>リプレイ記録用に、実際に選ばれた素材と音の高さを再生識別子から読み取ります。</summary>
		internal bool TryReadPlayback(SoundHandle handle, out AudioClip clip, out float pitch, out float clipGain)
		{
			SoundVoice voice = Resolve(handle);
			clip = voice != null ? voice.Source.clip : null;
			pitch = voice != null ? voice.Source.pitch : 1f;
			clipGain = voice?.ClipGain ?? 1f;
			return clip != null;
		}

		/// <summary>無音やループ音を除き、単発音の再生完了待ちに使う目安の秒数を取得します。</summary>
		internal bool TryGetOneShotDuration(SoundHandle handle, out float duration)
		{
			duration = 0f;
			SoundVoice voice = Resolve(handle);
			if (voice == null || voice.Source.clip == null || voice.Source.loop || voice.Source.mute ||
				AudioListener.pause || AudioListener.volume <= 0f || SoundMixerController.GetGain(false) <= 0f ||
				voice.Data.Volume <= 0f || voice.ClipGain <= 0f ||
				(voice.Data.Category != null && voice.Data.Category.Gain <= 0f)) return false;

			float pitch = Mathf.Abs(voice.Source.pitch);
			if (pitch <= 0f || !float.IsFinite(pitch)) return false;
			duration = voice.Source.clip.length / pitch;
			return float.IsFinite(duration) && duration > 0f;
		}

		internal bool HasActiveMusic => m_MusicPool != null && m_MusicPool.HasActiveVoices;

		internal float SceneExitSeSeconds => m_Settings.SceneExitSeSeconds;
		internal float SceneExitBgmSeconds => m_Settings.SceneExitBgmSeconds;

		internal double FadeOutMusicForTransition() => m_MusicPool != null ? m_MusicPool.FadeOutForTransition(SceneExitBgmSeconds) : 0d;

		internal void StopMusicForTransition() => m_MusicPool?.StopAll();

		internal void SuppressSceneAudio() => m_SuppressedScene = SceneManager.GetActiveScene();

		internal void ResumeSceneAudio() => m_SuppressedScene = default;

		internal bool HasActiveTransitionAudio => HasActiveMusic || (m_Pool != null && m_Pool.HasActiveVoices);

		internal double FadeOutSeForTransition() => m_Pool != null ? m_Pool.FadeOutForTransition(SceneExitSeSeconds) : 0d;

		internal void StopSeForTransition() => m_Pool?.StopAll();

		/// <summary>音楽のロードと遷移の計測をデバッグ表示へ通知します。</summary>
		public enum EBgmDebugCategory
		{
			Playback,
			Preload,
			Waiting
		}

		public static event System.Action<AudioClip, string, double, EBgmDebugCategory> BgmDebugReported;

		[System.Diagnostics.Conditional("UNITY_EDITOR")]
		[System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
		internal static void ReportBgmDebug(AudioClip clip, string message, EBgmDebugCategory category = EBgmDebugCategory.Playback)
		{
			try { BgmDebugReported?.Invoke(clip, message, Time.realtimeSinceStartupAsDouble, category); }
			catch (System.Exception exception) { Debug.LogException(exception); }
		}

		internal SoundHandle ReplayShot(SoundData data, Vector3? position, AudioClip clip, float pitch, float clipGain = 1f, float volumeScale = 1f)
		{
			return StartVoice(data, position, null, false, ESoundLifetime.Persistent, default, clip: clip, pitch: pitch, clipGain: clipGain, volumeScale: volumeScale);
		}

		/// <summary>対象の現在位置から再生し、その移動に追従します。対象の破棄や非アクティブ化を検出すると停止します。</summary>
		public SoundHandle PlayAttached(SoundData data, Transform target)
		{
			if (target == null || !target.gameObject.activeInHierarchy)
			{
				return default;
			}
			return StartVoice(data, target.position, target, true, ESoundLifetime.Target, default);
		}

		/// <summary>発生元を基準に、SoundDataで選んだ位置・形式・寿命を使って再生します。</summary>
		public SoundHandle Play(SoundData data, Transform origin)
		{
			return PlayConfigured(data, origin, false);
		}

		/// <summary>座標指定の音には発生時の位置を使い、追従と寿命は発生元を基準に扱います。</summary>
		public SoundHandle Play(SoundData data, Transform origin, Vector3? eventPosition, float volumeScale = 1f)
		{
			return PlayConfigured(data, origin, false, eventPosition, volumeScale);
		}

		/// <summary>曲を切り替えます。前の曲のフェードアウトと新しい曲のフェードインを同時に進めます。</summary>
		public SoundHandle PlayBgm(SoundData data, Transform origin)
		{
			return PlayBgm(data, origin, 1f);
		}

		internal SoundHandle PlayBgm(SoundData data, Transform origin, float volumeScale)
		{
			return PlayConfigured(data, origin, true, volumeScale: volumeScale);
		}

		/// <summary>現在の曲を、その曲の終了時間設定に従って停止します。</summary>
		public void StopBgm()
		{
			m_BgmPlayer?.StopCurrent();
		}

		private SoundHandle PlayConfigured(SoundData data, Transform origin, bool music, Vector3? eventPosition = null, float volumeScale = 1f)
		{
			if (data == null || origin == null || !origin.gameObject.activeInHierarchy)
			{
				return default;
			}
			Vector3? position = data.Position == ESoundPosition.TwoDimensional ? (Vector3?)null :
				data.Position == ESoundPosition.WorldPosition ? eventPosition ?? origin.position : origin.position;
			// シーン曲は常駐する再生窓口から依頼されるため、その時点のアクティブシーンに結び付けます。
			Scene scene = music && origin == transform ? SceneManager.GetActiveScene() : origin.gameObject.scene;
			return StartVoice(data, position, origin, data.Position == ESoundPosition.Attached, data.Lifetime, scene, music, true, volumeScale: volumeScale);
		}

		private SoundHandle StartVoice(SoundData data, Vector3? position, Transform target, bool follow, ESoundLifetime lifetime, Scene scene, bool music = false, bool configured = false, AudioClip clip = null, float? pitch = null, float clipGain = 1f, float volumeScale = 1f)
		{
			if (!isActiveAndEnabled || m_Pool == null || data == null ||
				(m_SuppressedScene.IsValid() && m_SuppressedScene == SceneManager.GetActiveScene()))
			{
				return default;
			}
			if (!data.TryValidate(out string error) || (position.HasValue && !data.TryValidateSpatial(out error)))
			{
#if UNITY_EDITOR
				PlaybackReported?.Invoke(data, error);
#endif
				return default;
			}
			SoundVoice voice;
			SoundHandle handle;
			bool rented;
			float fadeIn = data.FadeInDuration;
			if (clip != null)
			{
				// 記録済みの発音は、リプレイ速度によって再びクールダウンに掛からないようにします。
				rented = m_Pool.TryRent(out voice, out handle, data.Priority);
			}
			else
			{
				rented = music ? m_BgmPlayer.TryRent(ref fadeIn, out voice, out handle) : m_SePlayer.TryRent(data, target, out voice, out handle);
			}
			if (!rented)
			{
#if UNITY_EDITOR
				PlaybackReported?.Invoke(data, "再生制限中 (上限またはクールダウン)");
#endif
				return default;
			}
			voice.Play(data, position, target, follow, lifetime, scene, fadeIn, music, configured, clip, pitch, clipGain, volumeScale);
			if (Debug.isDebugBuild) VoiceStarted?.Invoke(data, voice.Source.clip, voice.ClipGain);
#if UNITY_EDITOR
			PlaybackReported?.Invoke(data, $"再生開始 {voice.Source.clip.name} 素材倍率 {voice.ClipGain:F2}");
#endif
			return handle;
		}

		private SoundVoice Resolve(SoundHandle handle) => m_Pool?.Resolve(handle) ?? m_MusicPool?.Resolve(handle);

		/// <summary>この識別子の音源を貸し出し中ならtrueです。一時停止中も含みます。</summary>
		public bool IsActive(SoundHandle handle) => Resolve(handle) != null;

		/// <summary>この音の再生が進行中ならtrueです。距離や音量による無音は含みます。</summary>
		public bool IsPlaying(SoundHandle handle) => Resolve(handle)?.IsPlaying == true;

		/// <summary>この音だけを現在位置で一時停止します。</summary>
		public bool Pause(SoundHandle handle) => Resolve(handle)?.SetPaused(true) == true;

		/// <summary>一時停止した音を元の位置から再開します。</summary>
		public bool Resume(SoundHandle handle) => Resolve(handle)?.SetPaused(false) == true;

		/// <summary>この音だけの音量倍率を0から1で設定します。距離減衰とカテゴリ音量も引き続き適用します。</summary>
		public bool SetVolume(SoundHandle handle, float scale)
		{
			SoundVoice voice = Resolve(handle);
			if (voice == null || !float.IsFinite(scale)) return false;
			voice.SetVolume(scale);
			return true;
		}

		/// <summary>この音だけの再生速度と高さを変更します。正の値から3倍まで指定できます。</summary>
		public bool SetPitch(SoundHandle handle, float pitch)
		{
			SoundVoice voice = Resolve(handle);
			if (voice == null || !(pitch > 0f && pitch <= 3f)) return false;
			voice.SetPitch(pitch);
			return true;
		}

		/// <summary>指定した再生を停止します。無効または返却済みの識別子を渡した場合はfalseを返します。</summary>
		public bool Stop(SoundHandle handle)
		{
			return m_Pool != null && (m_Pool.Stop(handle) || m_MusicPool.Stop(handle));
		}

		/// <summary>再生中の音を、その音に設定されたフェードアウト時間で停止します。</summary>
		public bool FadeOut(SoundHandle handle)
		{
			SoundVoice voice = Resolve(handle);
			if (voice == null)
			{
				return false;
			}
			return voice.IsFadingOut || FadeOut(handle, voice.Data.FadeOutDuration);
		}

		/// <summary>指定した秒数で音量を下げて停止します。0秒ならその場で停止します。</summary>
		public bool FadeOut(SoundHandle handle, float seconds)
		{
			SoundVoice voice = Resolve(handle);
			if (voice == null || !float.IsFinite(seconds) || seconds < 0f) return false;
			if (seconds == 0f)
			{
				return Stop(handle);
			}
			if (voice.IsMusic) ReportBgmDebug(voice.Source.clip, "フェードアウト開始");
			voice.BeginFadeOut(seconds);
			return true;
		}

		internal float EstimateGainAtDistance(SoundHandle handle, float distance) => Resolve(handle)?.EstimateGainAtDistance(distance) ?? 0f;

		public float GetClipGain(SoundHandle handle) => Resolve(handle)?.ClipGain ?? 1f;

		/// <summary>デバッガーが現在貸し出し中の音源と設定を対応付けるために使います。</summary>
		public bool TryInspect(AudioSource source, out SoundData data, out Transform target, out SoundHandle handle)
		{
			return m_Pool.TryInspect(source, out data, out target, out handle) ||
				m_MusicPool.TryInspect(source, out data, out target, out handle);
		}

#if UNITY_EDITOR
		public static event System.Action<SoundData, string> PlaybackReported;
#endif

		private void LateUpdate()
		{
			m_Pool?.CollectFinished(updateVoices: true);
			m_MusicPool?.CollectFinished(updateVoices: true);
			m_SePlayer?.ClearExpired();
		}

		private void OnDisable()
		{
			m_Pool?.StopAll();
			m_MusicPool?.StopAll();
		}

		private void OnDestroy()
		{
			SceneManager.activeSceneChanged -= OnActiveSceneChanged;
			SceneManager.sceneUnloaded -= FadeOutSceneMusic;
			m_Pool?.Dispose();
			m_MusicPool?.Dispose();
			if (Instance == this)
			{
				Instance = null;
			}
		}
	}
}
