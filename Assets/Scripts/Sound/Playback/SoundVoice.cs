using UnityEngine;

using UnityEngine.SceneManagement;

namespace SoundSystem
{
	/// <summary>1台のAudioSourceに設定を適用し、現在貸し出している1音を再生します。</summary>
	internal sealed class SoundVoice
	{
		private readonly AudioSource m_Source;
		private readonly Transform m_Transform;
		private readonly AnimationCurve m_DefaultRolloff;
		private Vector3? m_WorldPosition;
		private Transform m_Target;
		private bool m_IsAttached;
		private ESoundLifetime m_Lifetime;
		private Scene m_OriginScene;
		internal Scene OriginScene => m_OriginScene;
		private double m_FadeStart;
		private double m_StartedAt;
		private float m_FadeDuration;
		private float m_StartVolume;
		private float m_Envelope;
		private float m_PitchSample;
		private float? m_PitchOverride;
		private float m_VolumeScale;
		private string m_ClipId;
		private SoundClipGainFilter m_GainFilter;
		internal float ClipGain { get; private set; }
		internal float SourceGain => m_Source.volume * (m_GainFilter != null ? m_GainFilter.Gain : 1f);
		private bool m_Paused;
		private double m_PauseStarted;
		private double FadeTime => m_Paused ? m_PauseStarted : AudioSettings.dspTime;
		internal bool IsPlaying => !m_Paused && !AudioListener.pause && m_Source.isPlaying;
		private int m_Revision;
		private bool m_Music;
		private bool m_Configured;
		private ESoundPosition m_PositionMode;
		internal AudioSource Source => m_Source;
		internal Transform FollowTarget => m_IsAttached ? m_Target : null;
		private bool m_FadingOut;
		internal bool IsFadingOut => m_FadingOut;
		internal bool IsMusic => m_Music;
		internal double RemainingFadeOutSeconds => m_FadingOut ? System.Math.Max(0d, m_FadeStart + m_FadeDuration - FadeTime) : 0d;
		private bool m_SilentBeyondMax;
		private OcclusionProcessor m_Occlusion;
		private static AudioListener m_Listener;
		private static double m_NextListenerSearch;

		internal SoundData Data { get; private set; }
		internal ulong Generation { get; private set; }
		internal bool InUse { get; private set; }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ResetListener()
		{
			m_Listener = null;
			m_NextListenerSearch = 0d;
		}

		internal SoundVoice(Transform parent)
		{
			GameObject sourceObject = new GameObject("SoundVoice");
			m_Transform = sourceObject.transform;
			m_Transform.SetParent(parent, false);
			m_Source = sourceObject.AddComponent<AudioSource>();
			m_Source.playOnAwake = false;
			m_DefaultRolloff = m_Source.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
		}

		/// <summary>新しい貸し出しとして識別し、前回の停止指示が届かないようにします。</summary>
		internal void BeginLease()
		{
			m_StartedAt = AudioSettings.dspTime;
			Generation++;
			InUse = true;
		}

		/// <summary>開始位置と距離減衰を先に設定し、最初のフレームから指定した場所で鳴らします。</summary>
		internal void Play(SoundData data, Vector3? position, Transform target, bool follow, ESoundLifetime lifetime, Scene scene, float fadeIn, bool music = false, bool configured = false, AudioClip clip = null, float? pitch = null, float clipGain = 1f, float volumeScale = 1f)
		{
			m_WorldPosition = position;
			m_Target = target;
			m_IsAttached = follow;
			m_Lifetime = lifetime;
			m_OriginScene = scene;
			m_Configured = configured;
			m_PositionMode = data.Position;
			m_Music = music;
			Data = data;
			m_FadingOut = false;
			m_FadeStart = FadeTime;
			m_FadeDuration = fadeIn;
			m_Envelope = m_FadeDuration > 0f ? 0f : 1f;
			m_PitchOverride = pitch;
			m_VolumeScale = float.IsFinite(volumeScale) ? Mathf.Clamp01(volumeScale) : 1f;
			var entry = clip == null ? data.GetEntry(Random.Range(0, data.ClipCount)) : null;
			m_ClipId = entry?.Id;
			ClipGain = entry?.Gain ?? clipGain;
			m_Source.clip = entry != null ? entry.Clip : clip;
			m_PitchSample = Random.value;
			if (position.HasValue)
			{
				m_Transform.position = position.Value;
			}
			ApplySettings();
			m_Source.outputAudioMixerGroup = data.OutputMixerGroup;
			UpdateOcclusion();
			ApplyVolume(true);
			m_Source.Play();
		}

		internal bool IsLessImportantThan(SoundVoice other)
		{
			if (Data.Priority != other.Data.Priority) return Data.Priority > other.Data.Priority;
			float gain = EstimateGain();
			float otherGain = other.EstimateGain();
			return gain != otherGain ? gain < otherGain : m_StartedAt < other.m_StartedAt;
		}

		private float EstimateGain()
		{
			if (m_Paused) return 0f;
			float blend = m_Source.spatialBlend;
			AudioListener ear = blend > 0f ? GetListener() : null;
			if (ear == null) return SourceGain;
			float distance = Vector3.Distance(ear.transform.position, m_Transform.position);
			return EstimateGainAtDistance(distance);
		}

		/// <summary>同じ距離に対する推定音量を、音源の優先順位判定と端末別デバッガーに返します。</summary>
		/// <remarks>カスタムカーブの横軸は最大距離を1とします。2D音には距離減衰を掛けません。</remarks>
		internal float EstimateGainAtDistance(float distance)
		{
			float blend = m_Source.spatialBlend;
			if (blend <= 0f) return SourceGain;
			float min = m_Source.minDistance;
			float max = m_Source.maxDistance;
			float attenuation;
			switch (m_Source.rolloffMode)
			{
				case AudioRolloffMode.Custom:
					attenuation = Data.SpatialSettings.VolumeRolloff.Evaluate(Mathf.Clamp01(distance / max));
					break;
				case AudioRolloffMode.Linear:
					attenuation = 1f - Mathf.InverseLerp(min, max, distance);
					break;
				default:
					attenuation = min / Mathf.Clamp(distance, min, max);
					break;
			}
			return SourceGain * Mathf.Lerp(1f, attenuation, blend);
		}

		private float CurrentVolume => OutsideSilentRange() ? 0f : ClipGain * Data.Volume * m_VolumeScale * m_Envelope * (m_Occlusion != null ? m_Occlusion.Gain : 1f) * (Data.Category != null ? Data.Category.Gain : 1f) * SoundMixerController.GetGain(m_Music);

		private void ApplyVolume(bool newLease)
		{
			float volume = CurrentVolume;
			if (volume > 1f && m_GainFilter == null)
			{
				m_GainFilter = m_Source.gameObject.AddComponent<SoundClipGainFilter>();
				newLease = true;
			}
			if (m_GainFilter != null) m_GainFilter.Apply(Mathf.Max(1f, volume), newLease);
			float sourceVolume = Mathf.Clamp01(volume);
			if (m_Source.volume != sourceVolume) m_Source.volume = sourceVolume;
		}

		/// <summary>終点が無音のカーブでは、2D成分が混ざる設定でも最大距離の外へ音を通しません。</summary>
		private bool OutsideSilentRange()
		{
			if (!m_SilentBeyondMax)
			{
				return false;
			}
			AudioListener listener = GetListener();
			float radius = m_Source.maxDistance;
			return listener == null || (m_Transform.position - listener.transform.position).sqrMagnitude >= radius * radius;
		}

		private static AudioListener GetListener()
		{
			if ((m_Listener == null || !m_Listener.isActiveAndEnabled) && Time.realtimeSinceStartupAsDouble >= m_NextListenerSearch)
			{
				m_NextListenerSearch = Time.realtimeSinceStartupAsDouble + 0.25;
				m_Listener = null;
				foreach (var listener in Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
				{
					if (listener.isActiveAndEnabled)
					{
						m_Listener = listener;
						break;
					}
				}
			}
			return m_Listener != null && m_Listener.isActiveAndEnabled ? m_Listener : null;
		}

		private void UpdateOcclusion()
		{
			if (!m_WorldPosition.HasValue || Data.SpatialSettings.OcclusionLayers == 0)
			{
				return;
			}
			AudioListener listener = GetListener();
			if (listener == null)
			{
				m_Occlusion?.Clear();
				return;
			}
			if (m_Occlusion == null)
			{
				m_Occlusion = m_Source.gameObject.AddComponent<OcclusionProcessor>();
			}
			m_Occlusion.Tick(Data.SpatialSettings, listener.transform.position);
		}

		/// <summary>選曲と再生時間を保ったまま、Inspectorで変更した値を現在の音源に適用します。</summary>
		private void ApplySettings()
		{
			m_Revision = Data.Revision;
			if (m_Configured)
			{
				m_Lifetime = Data.Lifetime;
				if (Data.Position != m_PositionMode)
				{
					m_PositionMode = Data.Position;
					m_IsAttached = m_PositionMode == ESoundPosition.Attached;
					m_WorldPosition = m_PositionMode == ESoundPosition.TwoDimensional ? (Vector3?)null :
						(m_Target != null ? m_Target.position : m_Transform.position);
				}
			}
			if (!m_WorldPosition.HasValue || Data.SpatialSettings.OcclusionLayers == 0)
			{
				m_Occlusion?.Clear();
			}
			m_SilentBeyondMax = false;
			if (m_WorldPosition.HasValue)
			{
				SoundSpatialSettings spatial = Data.SpatialSettings;
				m_Source.maxDistance = spatial.MaxDistance;
				m_Source.minDistance = spatial.MinDistance;
				if (spatial.RolloffMode == AudioRolloffMode.Custom)
				{
					m_Source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, spatial.VolumeRolloff);
					m_SilentBeyondMax = spatial.VolumeRolloff.Evaluate(1f) == 0f;
				}
				m_Source.rolloffMode = spatial.RolloffMode;
				m_Source.spatialBlend = spatial.SpatialBlend;
				m_Source.spread = spatial.Spread;
				m_Source.dopplerLevel = spatial.DopplerLevel;
				m_Source.reverbZoneMix = spatial.ReverbZoneMix;
			}
			else
			{
				m_Source.spatialBlend = 0f;
			}
			m_Source.pitch = m_PitchOverride ?? Mathf.Lerp(Data.PitchRange.x, Data.PitchRange.y, m_PitchSample);
			m_Source.priority = Data.Priority;
			m_Source.loop = Data.Loop;
		}

		/// <summary>一時停止中は再生位置とフェードの経過時間を保持します。</summary>
		internal bool SetPaused(bool paused)
		{
			if (m_Paused == paused || HasFinished) return false;
			double now = AudioSettings.dspTime;
			if (paused)
			{
				m_PauseStarted = now;
				m_Source.Pause();
			}
			else
			{
				m_FadeStart += now - m_PauseStarted;
				m_Source.UnPause();
			}
			m_Paused = paused;
			return true;
		}

		internal void SetVolume(float scale)
		{
			m_VolumeScale = Mathf.Clamp01(scale);
			ApplyVolume(false);
		}

		internal void SetPitch(float pitch)
		{
			m_PitchOverride = pitch;
			m_Source.pitch = pitch;
		}

		/// <summary>現在の音量から徐々に下げ、指定秒数が経過したら回収します。</summary>
		internal void BeginFadeOut(float duration)
		{
			m_FadingOut = true;
			m_FadeStart = FadeTime;
			m_StartVolume = m_Envelope;
			m_FadeDuration = duration;
		}

		internal bool FadeOutOnSceneExit(float? seconds = null)
		{
			float duration = seconds ?? Data.FadeOutDuration;
			if (m_Paused || AudioListener.pause || (seconds.HasValue && duration <= 0f) ||
				(!m_FadingOut && duration <= 0f)) return false;
			// 常駐プールで最後の音量変化だけを再生し、元のシーンや追従対象の破棄から切り離します。
			m_Lifetime = ESoundLifetime.Persistent;
			m_IsAttached = false;
			m_Target = null;
			if (!m_FadingOut || (seconds.HasValue && RemainingFadeOutSeconds > duration)) BeginFadeOut(duration);
			return true;
		}

		internal bool HasFinished => InUse && ((!m_Paused && !AudioListener.pause && !m_Source.isPlaying) ||
			(m_Lifetime == ESoundLifetime.Scene && !m_OriginScene.isLoaded) ||
			(m_Lifetime == ESoundLifetime.Target && (m_Target == null || !m_Target.gameObject.activeInHierarchy)) ||
			(m_FadingOut && FadeTime >= m_FadeStart + m_FadeDuration));

		/// <summary>移動後の座標に音源を合わせ、対象の消失または再生終了で返却が必要ならtrueを返します。</summary>
		internal bool UpdatePositionAndCheckFinished()
		{
			if (!InUse)
			{
				return false;
			}
			if (Data.Revision != m_Revision)
			{
				m_Revision = Data.Revision;
				var entry = Data.FindEntry(m_ClipId);
				if (entry != null && entry.Clip == m_Source.clip) ClipGain = entry.Gain;
				bool spatial = m_Configured ? Data.Position != ESoundPosition.TwoDimensional : m_WorldPosition.HasValue;
				if (Data.TryValidate(out _) && (!spatial || Data.TryValidateSpatial(out _)))
				{
					ApplySettings();
				}
			}
			if (m_Lifetime == ESoundLifetime.Scene && !m_OriginScene.isLoaded)
			{
				return true;
			}
			if (m_IsAttached || m_Lifetime == ESoundLifetime.Target)
			{
				// 追従対象の子にすると、対象の破棄に巻き込まれてプールの音源も失われます。
				if (m_Target == null || !m_Target.gameObject.activeInHierarchy)
				{
					if (m_Lifetime == ESoundLifetime.Target)
					{
						return true;
					}
					m_IsAttached = false;
					m_Target = null;
				}
				else if (m_IsAttached)
				{
					m_WorldPosition = m_Target.position;
				}
			}
			if (m_WorldPosition.HasValue)
			{
				m_Transform.position = m_WorldPosition.Value;
			}
			if (m_FadeDuration > 0f)
			{
				float progress = Mathf.Clamp01((float)((FadeTime - m_FadeStart) / m_FadeDuration));
				float gain = m_FadingOut ? 1f - progress : progress;
				// BGMは正弦曲線で重ね、切り替えの中央で2曲の音量が落ち込むのを抑えます。
				if (m_Music) gain = Mathf.Sin(gain * Mathf.PI * 0.5f);
				m_Envelope = m_FadingOut ? m_StartVolume * gain : gain;
				if (progress >= 1f)
				{
					m_FadeDuration = 0f;
					if (m_FadingOut)
					{
						return true;
					}
				}
			}
			UpdateOcclusion();
			ApplyVolume(false);
			if (m_Source.outputAudioMixerGroup != Data.OutputMixerGroup)
			{
				m_Source.outputAudioMixerGroup = Data.OutputMixerGroup;
			}
			return !m_Paused && !AudioListener.pause && !m_Source.isPlaying;
		}

		internal void Reset()
		{
			m_Source.Stop();
			m_GainFilter?.Apply(1f, true);
			m_ClipId = null;
			m_Paused = false;
			m_Occlusion?.Clear();
			if (m_WorldPosition.HasValue)
			{
				if (m_Source.rolloffMode == AudioRolloffMode.Custom)
				{
					m_Source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, m_DefaultRolloff);
				}
				m_Source.rolloffMode = AudioRolloffMode.Logarithmic;
				m_Source.minDistance = 1f;
				m_Source.maxDistance = 500f;
				m_Source.spread = 0f;
				m_Source.dopplerLevel = 1f;
				m_Source.reverbZoneMix = 1f;
				m_Transform.localPosition = Vector3.zero;
			}
			m_WorldPosition = null;
			m_Target = null;
			m_IsAttached = false;
			Data = null;
			m_FadeDuration = 0f;
			m_OriginScene = default;
			m_Lifetime = default;
			m_Source.clip = null;
			m_Source.outputAudioMixerGroup = null;
			m_Source.loop = false;
			m_Source.volume = 1f;
			m_Source.pitch = 1f;
			m_Source.priority = 128;
			m_Source.spatialBlend = 0f;
			InUse = false;
		}

		/// <summary>管理コンポーネントだけが取り外された場合も、所有していた音源を片付けます。</summary>
		internal void Dispose()
		{
			if (m_Source != null)
			{
				Object.Destroy(m_Source.gameObject);
			}
		}
	}
}
