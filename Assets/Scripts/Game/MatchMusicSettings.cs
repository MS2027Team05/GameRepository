using SoundSystem;
using UnityEngine;

/// <summary>試合時間に対する各曲の開始位置と、得点後に優先する曲をまとめます。</summary>
[CreateAssetMenu(menuName = "Sound/Match Music Settings")]
public sealed class MatchMusicSettings : ScriptableObject
{
	[SerializeField, InspectorName("序盤BGM"), Tooltip("試合開始から中盤まで繰り返す曲です。")] private SoundData m_Opening;
	[SerializeField, InspectorName("中盤BGM"), Tooltip("中盤開始割合に達した時点で切り替える曲です。")] private SoundData m_Middle;
	[SerializeField, InspectorName("終盤BGM"), Tooltip("終盤開始割合から試合終了まで流す曲です。")] private SoundData m_Final;
	[SerializeField, InspectorName("再開BGM"), Tooltip("得点後にプレー可能になった時点から流す曲です。")] private SoundData m_Restart;
	[SerializeField, InspectorName("リプレイBGM"), Tooltip("リプレイの再生中だけ流す曲です。")] private SoundData m_Replay;
	internal SoundData ReplayTrack => m_Replay;
	[SerializeField, Range(0, 100), InspectorName("中盤開始 (%)"), Tooltip("試合全体の何パーセントが経過したら中盤にするかを指定します。")] private int m_MiddlePercent;
	[SerializeField, Range(0, 100), InspectorName("終盤開始 (%)"), Tooltip("中盤以降の値を指定します。等しい場合は序盤から終盤へ直接移ります。")] private int m_FinalPercent;
	[SerializeField, Min(0f), InspectorName("再開曲の秒数"), Tooltip("得点後の再開から専用曲を流す秒数です。0なら通常の区間曲を使います。")] private float m_RestartSeconds;
	[SerializeField, InspectorName("終盤を再開曲より優先"), Tooltip("オンなら終盤に入った時点で終盤曲にします。オフなら再開曲を指定秒数まで流します。")] private bool m_PreferFinal;

	internal int Revision { get; private set; }

	private void OnValidate()
	{
		Revision++;
	}

	internal bool InRestartWindow(double elapsed) => elapsed >= 0 && elapsed < m_RestartSeconds;

	internal SoundData SelectTrack(int duration, int remaining, double sinceRestart)
	{
		if (duration <= 0) return null;
		long progress = (long)(duration - Mathf.Clamp(remaining, 0, duration)) * 100;
		bool final = progress >= (long)duration * Mathf.Max(m_MiddlePercent, m_FinalPercent);
		if (m_Restart != null && InRestartWindow(sinceRestart) && !(final && m_PreferFinal)) return m_Restart;
		if (final) return m_Final;
		return progress >= (long)duration * m_MiddlePercent ? m_Middle : m_Opening;
	}
}
