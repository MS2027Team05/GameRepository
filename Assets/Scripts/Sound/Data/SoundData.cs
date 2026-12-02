using UnityEngine;
using UnityEngine.Audio;

namespace SoundSystem
{
	public enum ESoundPosition
	{
		[InspectorName("2D")] TwoDimensional,
		[InspectorName("座標指定")] WorldPosition,
		[InspectorName("対象に追従")] Attached
	}

	public enum ESoundLifetime
	{
		[InspectorName("シーン内")] Scene,
		[InspectorName("対象の生存中")] Target,
		[InspectorName("永続")] Persistent
	}

	/// <summary>
	/// 音声素材と再生設定を保持する共有データです。
	/// 再生中の状態は保持しません。
	/// </summary>
	/// <remarks>ゲーム側は同じ設定を複数回指定できます。再生位置や終了状態は再生ごとのSoundVoiceが管理します。</remarks>
	[CreateAssetMenu(fileName = "SoundData", menuName = "Sound/Sound Data")]
	public sealed class SoundData : ScriptableObject
	{
		[Header("音の分類")]
		[InspectorName("カテゴリ"), Tooltip("BGM・SE・UI・Voice・Ambientなどの分類アセットを選びます。カテゴリには共通のMixer出力先を指定できます。")]
		[SerializeField] private SoundCategory m_Category;
		[InspectorName("再生位置"), Tooltip("2Dは画面全体、座標指定は発生時の位置、対象に追従は移動する対象の位置から聞こえます。")]
		[SerializeField] private ESoundPosition m_Position;
		[InspectorName("ループ再生"), Tooltip("オフは単発、オンは繰り返しです。ループ中でも寿命に達するか停止指示を受けると終了します。")]
		[SerializeField] private bool m_Loop;
		[InspectorName("寿命"), Tooltip("シーン内は発生元のシーン終了時、対象の生存中は対象の非アクティブ化・破棄時に停止します。永続はシーンを越えます。単発の自然終了と明示停止は全方式で有効です。")]
		[SerializeField] private ESoundLifetime m_Lifetime;

		[Header("音声素材")]
		[Tooltip("再生する音声素材(AudioClip)を登録します。複数ある場合は再生のたびに1つを選びます。空の要素があると再生できません。")]
		[SerializeField] private AudioClip[] m_Clips;
		[Tooltip("この音だけ別のMixerグループへ送る場合に指定します。空欄ならカテゴリの出力先を使います。")]
		[SerializeField] private AudioMixerGroup m_OutputMixerGroup;

		[Header("再生設定")]
		[Tooltip("この音の基本音量です。0は無音、1は素材本来の音量です。")]
		[SerializeField, Range(0f, 1f)] private float m_Volume;
		[Tooltip("音の高さと再生速度の範囲です。Xが最小、Yが最大で、どちらも1なら元の高さと速さです。0より大きく3以下に設定します。")]
		[SerializeField] private Vector2 m_PitchRange;
		[Tooltip("再生開始から設定音量まで大きくする時間(秒)です。0は瞬時です。")]
		[SerializeField, Min(0f)] private float m_FadeInDuration;
		[Tooltip("音を消すまでにかける時間(秒)です。0は瞬時です。")]
		[SerializeField, Min(0f)] private float m_FadeOutDuration;

		[Header("再生制限")]
		[Tooltip("多数の音が重なったときにUnityがこの音を残す優先度です。数字が小さいほど優先されます。")]
		[SerializeField, Range(0, 256)] private int m_Priority;
		[Tooltip("この音を同時に何個まで鳴らすかを指定します。0は音ごとの制限なしです。")]
		[SerializeField, Min(0)] private int m_MaxInstances;
		[Tooltip("この音を再び鳴らせるまでの待ち時間(秒)です。0は待ち時間なしです。")]
		[SerializeField, Min(0f)] private float m_Cooldown;
		[InspectorName("発生元ごとに待ち時間を管理"), Tooltip("オンにすると、同じ音でも別のプレイヤーや物体からは同時に鳴らせます。発生元を指定しない再生は共通の待ち時間を使います。")]
		[SerializeField] private bool m_CooldownPerEmitter;

		[Header("空間音響設定")]
		[Tooltip("3D再生時の聴こえ方を設定します。開くと距離や減衰カーブを編集できます。2D再生では使いません。")]
		[SerializeField] private SoundSpatialSettings m_SpatialSettings;

		internal int Revision { get; private set; }

		private void OnValidate()
		{
			m_SpatialSettings?.OrientRolloffPreset();
			Revision++;
		}

		public int ClipCount => m_Clips == null ? 0 : m_Clips.Length;
		public SoundCategory Category => m_Category;
		public ESoundPosition Position => m_Position;
		public ESoundLifetime Lifetime => m_Lifetime;
		public AudioMixerGroup OutputMixerGroup => m_OutputMixerGroup != null ? m_OutputMixerGroup : m_Category?.OutputMixerGroup;
		public float Volume => m_Volume;
		public Vector2 PitchRange => m_PitchRange;
		public bool Loop => m_Loop;
		public float FadeInDuration => m_FadeInDuration;
		public float FadeOutDuration => m_FadeOutDuration;
		public int Priority => m_Priority;
		public int MaxInstances => m_MaxInstances;
		public float Cooldown => m_Cooldown;
		internal bool CooldownPerEmitter => m_CooldownPerEmitter;
		public SoundSpatialSettings SpatialSettings => m_SpatialSettings;

		/// <summary>
		/// 指定したインデックスの音声素材を取得します。
		/// </summary>
		public AudioClip GetClip(int index)
		{
			return index >= 0 && index < ClipCount ? m_Clips[index] : null;
		}

		/// <summary>
		/// 2Dと3Dに共通する再生設定を検証します。
		/// </summary>
		public bool TryValidate(out string error)
		{
			if (ClipCount == 0)
			{
				error = "AudioClipが登録されていません。";
				return false;
			}

			for (int i = 0; i < ClipCount; i++)
			{
				if (m_Clips[i] == null)
				{
					error = "AudioClipに未設定の要素があります。";
					return false;
				}
			}

			if (!(m_PitchRange.x > 0f && m_PitchRange.y >= m_PitchRange.x && m_PitchRange.y <= 3f))
			{
				error = "Pitch Rangeは0 < X <= Y <= 3となるように設定してください。";
				return false;
			}

			error = string.Empty;
			return true;
		}

		/// <summary>
		/// 空間音響の設定を検証します。
		/// </summary>
		public bool TryValidateSpatial(out string error)
		{
			if (m_SpatialSettings == null)
			{
				error = "空間音響設定がありません。";
				return false;
			}

			return m_SpatialSettings.TryValidate(out error);
		}
	}
}
