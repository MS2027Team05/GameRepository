using System.Collections.Generic;
using SoundSystem;
using UnityEngine;

/// <summary>値を音声設定配列の添字とリプレイ消音マスクのビット位置に使うため、既存項目の順序を維持します。</summary>
public enum EGameSound
{
	ActionHold,
	LockComplete,
	LowEnergy,
	SpecialMove,
	BallThrow,
	Discharge,
	BallCatch,
	Stunned,
	Footstep,
	Landing,
	Respawn,
	BallImpact,
	MenuClick,
	MenuMove,
	BallFlight,
	Countdown,
	BallLoop,
	BallWind,
	MatchStart,
	Goal
}

public sealed class GameSoundBank : ScriptableObject
{
	[Tooltip("各アクションで再生するSoundDataを用途の順に登録します。空のクリップは素材を入れるまで無音です。")]
	[SerializeField] private SoundData[] m_Sounds;
	[Tooltip("タイトルや結果画面で初めて音を鳴らした際に使う音源管理プレハブです。")]
	[SerializeField] private SoundManager m_ManagerPrefab;
	// 既存のアセットに保存されている旧プリセットを移行するために保持します。
	[SerializeField, HideInInspector] private ELegacySoundAudience[] m_Audiences;
	[SerializeField] private ESoundAudience[] m_AudienceMasks;
	[SerializeField, Min(0f), Tooltip("特殊移動の入力を何秒間保持したら長押し音を開始するかを指定します。")]
	private float m_SpecialMoveHoldSeconds;
	[SerializeField, Min(0f), Tooltip("投球後、最初の衝突までの累積移動距離がこの値に達すると飛翔音が1回鳴ります。0で無効です。")]
	private float m_FlightSoundDistance;
	[SerializeField, Tooltip("リプレイで消音するSEを用途ごとに保存します。")] private int m_ReplayMuted;
	[SerializeField, Min(0.01f), Tooltip("風音が設定音量に達する速度(ユニット/秒)です。速度が半分なら音量も半分になります。")]
	private float m_WindFullSpeed;
	[SerializeField, Min(0f), Tooltip("衝突音を再生する最低の法線方向速度です。")]
	private float m_ImpactMinSpeed;
	[SerializeField, Min(0f), Tooltip("衝突音の最大倍率に達する法線方向速度です。最低速度以下なら速度補正を行いません。")]
	private float m_ImpactFullSpeed;
	[SerializeField, Tooltip("横軸は正規化衝突速度、縦軸は音量倍率です。空なら線形補間します。")]
	private AnimationCurve m_ImpactVolumeCurve;

	private static GameSoundBank m_Bank;
	private static GameSoundBank Bank => m_Bank != null ? m_Bank : (m_Bank = Resources.Load<GameSoundBank>("GameSoundBank"));
	// 初期配置で使う復帰音を先に準備し、登録済みのSEを順に返します。
	internal static IEnumerable<SoundData> EnumeratePreloadTracks()
	{
		var bank = Bank;
		if (bank == null || bank.m_Sounds == null)
		{
			yield break;
		}

		int respawn = (int)EGameSound.Respawn;
		if (respawn < bank.m_Sounds.Length)
		{
			yield return bank.m_Sounds[respawn];
		}
		for (int i = 0; i < bank.m_Sounds.Length; i++)
		{
			if (i != respawn)
			{
				yield return bank.m_Sounds[i];
			}
		}
	}

	internal static bool HasPendingPreload
	{
		get
		{
			// 事前ロード要求済みのバンクだけを確認します。毎フレームResourcesを読み込みません。
			var bank = m_Bank;
			if (bank == null || bank.m_Sounds == null)
			{
				return false;
			}
			for (int i = 0; i < bank.m_Sounds.Length; i++)
			{
				if (AudioPreloader.IsLoading(bank.m_Sounds[i]))
				{
					return true;
				}
			}
			return false;
		}
	}

	internal static float SpecialMoveHoldSeconds => Bank != null ? Bank.m_SpecialMoveHoldSeconds : 0f;
	internal static float FlightSoundDistance => Bank != null ? Bank.m_FlightSoundDistance : 0f;
	public static bool UsesGlobalAudience(EGameSound cue) => cue == EGameSound.Countdown || cue == EGameSound.BallLoop ||
		cue == EGameSound.BallWind || cue == EGameSound.MatchStart || cue == EGameSound.Goal;

	internal static bool AllowsReplay(EGameSound cue) => Bank != null && (Bank.m_ReplayMuted & (1 << (int)cue)) == 0;
	internal static float WindGain(float speed) => Bank != null ? Mathf.Clamp01(speed / Mathf.Max(0.01f, Bank.m_WindFullSpeed)) : 0f;

	/// <summary>移行済みの行を優先し、未移行の行は旧設定を読み取ります。</summary>
	public ESoundAudience GetAudience(EGameSound cue)
	{
		int index = (int)cue;
		if (m_AudienceMasks != null && (uint)index < m_AudienceMasks.Length)
		{
			return m_AudienceMasks[index] & ESoundAudience.Everyone;
		}
		if (m_Audiences != null && (uint)index < m_Audiences.Length)
		{
			return GameSoundAudience.ConvertLegacy(m_Audiences[index]);
		}
		return DefaultAudience(cue);
	}

	private static ESoundAudience DefaultAudience(EGameSound cue) =>
		cue == EGameSound.ActionHold || cue == EGameSound.LockComplete || cue == EGameSound.LowEnergy ||
		cue == EGameSound.MenuClick || cue == EGameSound.MenuMove ? ESoundAudience.Self : ESoundAudience.Everyone;

	internal static ESoundAudience Audience(EGameSound cue) => Bank != null ? Bank.GetAudience(cue) : DefaultAudience(cue);

	internal static float ImpactGain(float speed)
	{
		var bank = Bank;
		if (bank == null) return 1f;
		if (speed <= 0f || speed < bank.m_ImpactMinSpeed) return 0f;
		if (bank.m_ImpactFullSpeed <= bank.m_ImpactMinSpeed) return 1f;
		float t = Mathf.InverseLerp(bank.m_ImpactMinSpeed, bank.m_ImpactFullSpeed, speed);
		return Mathf.Clamp01(bank.m_ImpactVolumeCurve != null && bank.m_ImpactVolumeCurve.length > 0
			? bank.m_ImpactVolumeCurve.Evaluate(t) : t);
	}

	internal static SoundManager GetOrCreateManager()
	{
		var bank = Bank;
		GetOrCreateManager(bank != null ? bank.m_ManagerPrefab : null);
		return SoundManager.Instance;
	}

	internal static SoundManager GetOrCreateManager(SoundManager prefab)
	{
		var manager = SoundManager.Instance;
		if (manager == null && prefab != null) manager = Instantiate(prefab);
		return manager;
	}

	/// <summary>開発時に、素材待ちの合図も端末別の履歴で確認するための通知です。</summary>
	internal static event System.Action<EGameSound> CueUnavailable;

	// 遷移開始時に既に鳴っていた他人のSEも、共有プールのHandle単位で止めます。
	private static SoundManager m_RemoteVoiceManager;
	private static readonly List<(ulong ClientId, SoundHandle Handle)> m_RemotePlayerVoices =
		new List<(ulong, SoundHandle)>();

	private static void RememberRemotePlayerSound(SoundManager manager, ulong clientId, SoundHandle handle)
	{
		if (manager == null || !handle.IsValid) return;
		if (m_RemoteVoiceManager != manager)
		{
			m_RemotePlayerVoices.Clear();
			m_RemoteVoiceManager = manager;
		}
		for (int i = m_RemotePlayerVoices.Count - 1; i >= 0; i--)
		{
			if (!manager.IsActive(m_RemotePlayerVoices[i].Handle)) m_RemotePlayerVoices.RemoveAt(i);
		}
		m_RemotePlayerVoices.Add((clientId, handle));
	}

	internal static void StopRemoteTutorialPlayerSounds(ulong clientId)
	{
		if (m_RemoteVoiceManager == null || m_RemoteVoiceManager != SoundManager.Instance)
		{
			m_RemotePlayerVoices.Clear();
			m_RemoteVoiceManager = null;
			return;
		}
		for (int i = m_RemotePlayerVoices.Count - 1; i >= 0; i--)
		{
			var voice = m_RemotePlayerVoices[i];
			if (voice.ClientId != clientId) continue;
			m_RemoteVoiceManager.Stop(voice.Handle);
			m_RemotePlayerVoices.RemoveAt(i);
		}
	}

	internal static SoundHandle Play(EGameSound cue, Transform origin, Vector3? eventPosition = null, float volumeScale = 1f)
	{
		return Play(cue, origin, eventPosition, volumeScale, out _);
	}

	/// <summary>再生対象と素材の確認を通過し、音源の貸し出しに失敗した場合だけ再試行を許可します。</summary>
	internal static SoundHandle Play(EGameSound cue, Transform origin, Vector3? eventPosition, float volumeScale, out bool retry)
	{
		retry = false;
		var bank = Bank;
		if (bank == null || bank.m_Sounds == null || origin == null || (uint)cue >= bank.m_Sounds.Length) return default;
		PlayerController actor = origin.GetComponentInParent<PlayerController>();
		if (actor != null && actor.IsSpawned && MatchManager.Instance != null &&
			MatchManager.Instance.ShouldHideTutorialPlayer(actor.OwnerClientId)) return default;
		if (ReplayPlayer.IsReplayActive && !AllowsReplay(cue)) return default;
		if (UsesGlobalAudience(cue) && !GameSoundAudience.CanHearGlobal(bank.GetAudience(cue)))
		{
			return default;
		}
		var data = bank.m_Sounds[(int)cue];
		if (data == null || data.ClipCount == 0 || data.GetClip(0) == null)
		{
			if (Debug.isDebugBuild) CueUnavailable?.Invoke(cue);
			return default;
		}
		var manager = GetOrCreateManager();
		if (manager != null && cue == EGameSound.MenuClick && !origin.gameObject.activeInHierarchy && data.Position == ESoundPosition.TwoDimensional)
		{
			origin = manager.transform;
		}
		SoundHandle handle = manager != null ? manager.Play(data, origin, eventPosition, volumeScale) : default;
		if (actor != null && actor.IsSpawned && !actor.IsOwner) RememberRemotePlayerSound(manager, actor.OwnerClientId, handle);
		retry = !handle.IsValid && manager != null && data.TryValidate(out _) &&
			(data.Position == ESoundPosition.TwoDimensional || data.TryValidateSpatial(out _));
		if (!handle.IsValid && Debug.isDebugBuild) CueUnavailable?.Invoke(cue);
		if (handle.IsValid && !ReplayPlayer.IsReplayActive && ReplaySoundTrack.ShouldRecord(cue, data.Loop) &&
			manager.TryReadPlayback(handle, out var clip, out float pitch, out float clipGain))
		{
			ReplaySoundTrack.Record(cue, handle, data, data.Position == ESoundPosition.WorldPosition ? eventPosition ?? origin.position : origin.position, clip, pitch, clipGain, volumeScale);
		}
		return handle;
	}
}
