using SoundSystem;
using UnityEngine;

/// <summary>ゲームの合図と音声設定の対応表です。音声素材は後から差し替えられます。</summary>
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
	MenuMove
}

public sealed class GameSoundBank : ScriptableObject
{
	[Tooltip("各アクションで再生するSoundDataを用途の順に登録します。空のクリップは素材を入れるまで無音です。")]
	[SerializeField] private SoundData[] m_Sounds;
	[Tooltip("タイトルや結果画面で初めて音を鳴らした際に使う音源管理プレハブです。")]
	[SerializeField] private SoundManager m_ManagerPrefab;
	[Tooltip("発生者のある合図について、音を再生する相手を用途ごとに設定します。味方・敵はプレイヤーの所属で判定します。")]
	[SerializeField] private ESoundAudience[] m_Audiences;

	internal static ESoundAudience Audience(EGameSound cue)
	{
		var bank = Bank;
		if (bank != null && bank.m_Audiences != null && (uint)cue < bank.m_Audiences.Length)
		{
			return bank.m_Audiences[(int)cue];
		}
		return cue == EGameSound.ActionHold || cue == EGameSound.LockComplete || cue == EGameSound.LowEnergy ||
			(cue == EGameSound.MenuClick || cue == EGameSound.MenuMove) ? ESoundAudience.LocalOnly : ESoundAudience.Everyone;
	}

	private static GameSoundBank m_Bank;
	private static GameSoundBank Bank => m_Bank != null ? m_Bank : (m_Bank = Resources.Load<GameSoundBank>("GameSoundBank"));

	/// <summary>開発時に、素材待ちの合図も端末別の履歴で確認するための通知です。</summary>
	internal static event System.Action<EGameSound> CueUnavailable;

	internal static SoundHandle Play(EGameSound cue, Transform origin, Vector3? eventPosition = null)
	{
		var bank = Bank;
		if (bank == null || bank.m_Sounds == null || origin == null || (uint)cue >= bank.m_Sounds.Length) return default;
		var data = bank.m_Sounds[(int)cue];
		if (data == null || data.ClipCount == 0 || data.GetClip(0) == null)
		{
			if (Debug.isDebugBuild) CueUnavailable?.Invoke(cue);
			return default;
		}
		var manager = SoundManager.Instance;
		if (manager == null && bank.m_ManagerPrefab != null) manager = Instantiate(bank.m_ManagerPrefab);
		// 閉じるボタンは先にパネルを非表示にすることがあるため、2Dの決定音は共通音源から鳴らします。
		if (manager != null && cue == EGameSound.MenuClick && !origin.gameObject.activeInHierarchy && data.Position == ESoundPosition.TwoDimensional)
		{
			origin = manager.transform;
		}
		SoundHandle handle = manager != null ? manager.Play(data, origin, eventPosition) : default;
		if (!handle.IsValid && Debug.isDebugBuild) CueUnavailable?.Invoke(cue);
		if (handle.IsValid && !data.Loop && cue != EGameSound.MenuClick && cue != EGameSound.MenuMove && !ReplayPlayer.IsReplayActive && manager.TryReadPlayback(handle, out var clip, out float pitch, out float clipGain))
		{
			ReplaySoundTrack.Record(data, data.Position == ESoundPosition.WorldPosition ? eventPosition ?? origin.position : origin.position, clip, pitch, clipGain);
		}
		return handle;
	}
}
