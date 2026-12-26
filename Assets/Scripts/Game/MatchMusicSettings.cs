using SoundSystem;
using UnityEngine;

/// <summary>試合曲の切り替えと初回カウントダウンの音量設定を保持します。</summary>
[CreateAssetMenu(menuName = "Sound/Match Music Settings")]
public sealed class MatchMusicSettings : ScriptableObject
{
	[SerializeField, InspectorName("チュートリアルBGM"), Tooltip("個別課題と自由練習の間に流す曲です。未設定なら再生しません。")] private SoundData m_Tutorial;
	[SerializeField, InspectorName("序盤BGM"), Tooltip("オープニングムービーから終盤まで流す曲です。")] private SoundData m_Opening;
	[SerializeField, InspectorName("終盤BGM"), Tooltip("終盤開始割合から試合終了まで流す曲です。")] private SoundData m_Final;
	[SerializeField, Range(0, 100), InspectorName("終盤開始 (%)"), Tooltip("試合全体の何パーセントが経過したら終盤曲へ切り替えるかを指定します。")] private int m_FinalPercent;
	[SerializeField, Range(0f, 1f), InspectorName("初回カウント中のBGM音量倍率"), Tooltip("通常のBGM音量に対する倍率です。0は無音、1は通常音量です。")] private float m_CountdownVolumeScale;
	[SerializeField, Min(0f), InspectorName("初回試合開始時の音量復帰時間 (秒)"), Tooltip("カウント終了後に通常音量へ戻す時間です。0は即時復帰です。")] private float m_CountdownRestoreSeconds;

	internal SoundData TutorialTrack => m_Tutorial;
	internal SoundData OpeningTrack => m_Opening;
	internal SoundData FinalTrack => m_Final;
	internal float CountdownVolumeScale => Mathf.Clamp01(m_CountdownVolumeScale);
	internal float CountdownRestoreSeconds => Mathf.Max(0f, m_CountdownRestoreSeconds);
	internal int Revision { get; private set; }

	private void OnValidate()
	{
		Revision++;
	}

	internal SoundData SelectTrack(int duration, int remaining)
	{
		if (duration <= 0) return m_Opening;
		long progress = (long)(duration - Mathf.Clamp(remaining, 0, duration)) * 100;
		return m_Final != null && progress >= (long)duration * m_FinalPercent ? m_Final : m_Opening;
	}
}
