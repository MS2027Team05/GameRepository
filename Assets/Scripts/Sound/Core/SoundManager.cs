using UnityEngine;

using UnityEngine.SceneManagement;

namespace SoundSystem
{
	/// <summary>2D音、ワールド座標の音、対象を追う音の再生と停止を受け付ける窓口です。</summary>
	/// <remarks>
	/// 1. ルートのGameObjectに配置し、SoundSettingsを割り当てて音源を準備します。
	/// 2. 再生依頼を受けたら素材を検証し、プールから音源を借りて再生します。
	/// 3. 呼び出し元に識別子を返し、明示停止または自然終了した音源を回収します。
	/// </remarks>
	[DisallowMultipleComponent]
	public sealed class SoundManager : MonoBehaviour
	{
		[Tooltip("Create > Sound > Sound Settingsで作ったアセットを割り当てます。用意する音源の数と上限をここから読み取ります。")]
		[SerializeField] private SoundSettings m_Settings;

		private AudioSourcePool m_Pool;
		private AudioSourcePool m_MusicPool;
		private SePlayer m_SePlayer;
		private BgmPlayer m_BgmPlayer;
		/// <summary>開発端末で再生を開始したすべての音を、デバッガーの短音履歴に渡します。</summary>
		internal static event System.Action<SoundData> VoiceStarted;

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
			m_MusicPool = new AudioSourcePool(transform, 0, 2);
			m_SePlayer = new SePlayer(m_Pool);
			m_BgmPlayer = new BgmPlayer(m_MusicPool);
			Instance = this;
			DontDestroyOnLoad(gameObject);
		}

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
		internal bool TryReadPlayback(SoundHandle handle, out AudioClip clip, out float pitch)
		{
			SoundVoice voice = m_Pool?.Resolve(handle) ?? m_MusicPool?.Resolve(handle);
			clip = voice != null ? voice.Source.clip : null;
			pitch = voice != null ? voice.Source.pitch : 1f;
			return clip != null;
		}

		internal SoundHandle ReplayAtPosition(SoundData data, Vector3 position, AudioClip clip, float pitch)
		{
			return StartVoice(data, position, null, false, ESoundLifetime.Persistent, default, clip: clip, pitch: pitch);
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

		/// <summary>曲を切り替えます。前の曲のフェードアウトと新しい曲のフェードインを同時に進めます。</summary>
		public SoundHandle PlayBgm(SoundData data, Transform origin)
		{
			return PlayConfigured(data, origin, true);
		}

		/// <summary>現在の曲を、その曲の終了時間設定に従って停止します。</summary>
		public void StopBgm()
		{
			m_BgmPlayer?.StopCurrent();
		}

		private SoundHandle PlayConfigured(SoundData data, Transform origin, bool music)
		{
			if (data == null || origin == null || !origin.gameObject.activeInHierarchy)
			{
				return default;
			}
			Vector3? position = data.Position == ESoundPosition.TwoDimensional ? (Vector3?)null : origin.position;
			return StartVoice(data, position, origin, data.Position == ESoundPosition.Attached, data.Lifetime, origin.gameObject.scene, music, true);
		}

		private SoundHandle StartVoice(SoundData data, Vector3? position, Transform target, bool follow, ESoundLifetime lifetime, Scene scene, bool music = false, bool configured = false, AudioClip clip = null, float? pitch = null)
		{
			if (!isActiveAndEnabled || m_Pool == null || data == null)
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
			if (clip != null)
			{
				// 記録済みの発音は、リプレイ速度によって再びクールダウンに掛からないようにします。
				rented = m_Pool.TryRent(out voice, out handle);
			}
			else
			{
				rented = music ? m_BgmPlayer.TryRent(out voice, out handle) : m_SePlayer.TryRent(data, target, out voice, out handle);
			}
			if (!rented)
			{
#if UNITY_EDITOR
				PlaybackReported?.Invoke(data, "再生制限中 (上限またはクールダウン)");
#endif
				return default;
			}
			voice.Play(data, position, target, follow, lifetime, scene, music, configured, clip, pitch);
			if (Debug.isDebugBuild) VoiceStarted?.Invoke(data);
#if UNITY_EDITOR
			PlaybackReported?.Invoke(data, "再生開始");
#endif
			return handle;
		}

		/// <summary>指定した再生を停止します。無効または返却済みの識別子を渡した場合はfalseを返します。</summary>
		public bool Stop(SoundHandle handle)
		{
			return m_Pool != null && (m_Pool.Stop(handle) || m_MusicPool.Stop(handle));
		}

		/// <summary>再生中の音を、その音に設定されたフェードアウト時間で停止します。</summary>
		public bool FadeOut(SoundHandle handle)
		{
			SoundVoice voice = m_Pool?.Resolve(handle) ?? m_MusicPool?.Resolve(handle);
			if (voice == null)
			{
				return false;
			}
			if (voice.Data.FadeOutDuration <= 0f)
			{
				return Stop(handle);
			}
			voice.BeginFadeOut(voice.Data.FadeOutDuration);
			return true;
		}

#if UNITY_EDITOR
		/// <summary>デバッガーが現在貸し出し中の音源と設定を対応付けるために使います。</summary>
		public bool TryInspect(AudioSource source, out SoundData data, out Transform target, out SoundHandle handle)
		{
			return m_Pool.TryInspect(source, out data, out target, out handle) ||
				m_MusicPool.TryInspect(source, out data, out target, out handle);
		}

		public static event System.Action<SoundData, string> PlaybackReported;
#endif

		private void LateUpdate()
		{
			m_Pool?.CollectFinished();
			m_MusicPool?.CollectFinished();
			m_SePlayer?.ClearExpired();
		}

		private void OnDisable()
		{
			m_Pool?.StopAll();
			m_MusicPool?.StopAll();
		}

		private void OnDestroy()
		{
			m_Pool?.Dispose();
			m_MusicPool?.Dispose();
			if (Instance == this)
			{
				Instance = null;
			}
		}
	}
}
