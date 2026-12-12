using TMPro;
using UnityEngine;

/// <summary>
/// ローディング待機幕内のテキストウェーブ演出、文言切り替え、およびプログレスバー進捗表示を制御します。
/// </summary>
public class LoadingOverlayVisualController : MonoBehaviour
{
	/// <summary>
	/// ローディング中に表示する文言種別。
	/// </summary>
	public enum ELoadingMessageMode
	{
		Loading = 0,
		WaitingForPlayers = 1,
	}

	private const string m_DefaultLoadingMessage = "Loading...";
	private const string m_DefaultWaitingPlayersMessage = "他のプレイヤーを待機しています...";
	private const float m_DefaultWaitingPlayersFontSize = 64f;
	private const float m_DefaultWaveAmplitude = 12f;
	private const float m_DefaultWaveSpeed = 8f;
	private const float m_DefaultWaveWidth = 1.6f;
	private const float m_DefaultWaveInterval = 0.6f;
	private const float m_DefaultProgressSmoothSpeed = 6f;

	[Header("UI要素参照")]
	[SerializeField] private TextMeshProUGUI m_StatusText;
	[SerializeField] private UnityEngine.UI.Image m_ProgressFillImage;

	[Header("表示文言設定")]
	[Tooltip("シーン読み込み中に表示する文言(空欄時は既定値 'Loading...')")]
	[SerializeField] private string m_LoadingMessage;
	[Tooltip("他プレイヤー待機中に表示する文言(空欄時は既定値 '他のプレイヤーを待機しています...')")]
	[SerializeField] private string m_WaitingPlayersMessage;
	[Tooltip("他プレイヤー待機中のみ使用するフォントサイズ(0以下で既定値64、通常サイズを超えない範囲で縮小)")]
	[SerializeField] private float m_WaitingPlayersFontSize;

	[Header("文字ウェーブ演出設定")]
	[Tooltip("1文字が上へ浮く高さ(px、0以下で既定値12)")]
	[SerializeField] private float m_WaveAmplitude;
	[Tooltip("波が左から右へ進む速度(文字/秒、0以下で既定値8)")]
	[SerializeField] private float m_WaveSpeed;
	[Tooltip("1つの波が同時に影響する幅(文字数、0以下で既定値1.6)")]
	[SerializeField] private float m_WaveWidth;
	[Tooltip("右端まで到達した後、次の波が始まるまでの待機時間(秒、0以下で既定値0.6)")]
	[SerializeField] private float m_WaveInterval;

	[Header("プログレスバー設定")]
	[Tooltip("プログレスバーの補間速度(1/秒、0以下で既定値6)")]
	[SerializeField] private float m_ProgressSmoothSpeed;

	private float m_TargetProgress;
	private float m_DisplayedProgress;
	private float m_DefaultFontSize;
	private float m_WaveStartTime;
	private bool m_HasCachedDefaultFontSize;
	private bool m_IsInWavePause;
	private ELoadingMessageMode m_CurrentMode;
	private string m_AppliedText;

	private void Awake()
	{
		EnsureDefaultFontSizeCached();
		InitializeProgressImage();
		ApplyMessage(ELoadingMessageMode.Loading);
		SetProgressImmediate(0f);
	}

	private void OnEnable()
	{
		m_WaveStartTime = Time.unscaledTime;
		m_IsInWavePause = false;
		ApplyMessage(m_CurrentMode);
	}

	private void OnDisable()
	{
		ResetTextVertices();
	}

	private void Update()
	{
		UpdateProgressBar();
		UpdateWaveText();
	}

	/// <summary>
	/// 文言種別と進捗値をまとめて設定します。
	/// </summary>
	public void SetDisplayState(ELoadingMessageMode mode, float progress, bool immediate)
	{
		ApplyMessage(mode);
		if (immediate)
		{
			SetProgressImmediate(progress);
		}
		else
		{
			SetTargetProgress(progress);
		}
	}

	/// <summary>
	/// 表示するメッセージ種別を切り替えます。
	/// </summary>
	public void ApplyMessage(ELoadingMessageMode mode)
	{
		m_CurrentMode = mode;
		if (m_StatusText == null)
		{
			return;
		}

		EnsureDefaultFontSizeCached();
		float nextFontSize = ResolveFontSize(mode);
		bool fontSizeChanged = !Mathf.Approximately(m_StatusText.fontSize, nextFontSize);
		if (fontSizeChanged)
		{
			m_StatusText.fontSize = nextFontSize;
		}

		string nextText = ResolveMessage(mode);
		bool textChanged = !string.Equals(m_AppliedText, nextText);
		if (textChanged)
		{
			m_AppliedText = nextText;
			m_StatusText.text = nextText;
		}

		if (fontSizeChanged || textChanged)
		{
			m_WaveStartTime = Time.unscaledTime;
			m_IsInWavePause = false;
			m_StatusText.ForceMeshUpdate();
		}
	}

	/// <summary>
	/// プログレスバーの目標進捗(0〜1)を設定します。
	/// </summary>
	public void SetTargetProgress(float progress)
	{
		m_TargetProgress = Mathf.Clamp01(progress);
	}

	/// <summary>
	/// プログレスバーを即座に指定値(0〜1)へ設定します。
	/// </summary>
	public void SetProgressImmediate(float progress)
	{
		float clamped = Mathf.Clamp01(progress);
		m_TargetProgress = clamped;
		m_DisplayedProgress = clamped;
		ApplyFillAmount(clamped);
	}

	private void InitializeProgressImage()
	{
		if (m_ProgressFillImage == null)
		{
			return;
		}

		m_ProgressFillImage.type = UnityEngine.UI.Image.Type.Filled;
		m_ProgressFillImage.fillMethod = UnityEngine.UI.Image.FillMethod.Horizontal;
		m_ProgressFillImage.fillOrigin = (int)UnityEngine.UI.Image.OriginHorizontal.Left;
		m_ProgressFillImage.raycastTarget = false;
	}

	private void EnsureDefaultFontSizeCached()
	{
		if (!m_HasCachedDefaultFontSize && m_StatusText != null)
		{
			m_DefaultFontSize = m_StatusText.fontSize;
			m_HasCachedDefaultFontSize = true;
		}
	}

	private float ResolveFontSize(ELoadingMessageMode mode)
	{
		if (mode == ELoadingMessageMode.WaitingForPlayers)
		{
			if (m_WaitingPlayersFontSize > 0.01f)
			{
				return m_WaitingPlayersFontSize;
			}

			return m_DefaultFontSize > 0.01f
				? Mathf.Min(m_DefaultFontSize, m_DefaultWaitingPlayersFontSize)
				: m_DefaultWaitingPlayersFontSize;
		}

		return m_DefaultFontSize > 0.01f ? m_DefaultFontSize : m_StatusText.fontSize;
	}

	private string ResolveMessage(ELoadingMessageMode mode)
	{
		if (mode == ELoadingMessageMode.WaitingForPlayers)
		{
			return !string.IsNullOrEmpty(m_WaitingPlayersMessage)
				? m_WaitingPlayersMessage
				: m_DefaultWaitingPlayersMessage;
		}

		return !string.IsNullOrEmpty(m_LoadingMessage)
			? m_LoadingMessage
			: m_DefaultLoadingMessage;
	}

	private void UpdateProgressBar()
	{
		if (m_ProgressFillImage == null)
		{
			return;
		}

		if (Mathf.Approximately(m_DisplayedProgress, m_TargetProgress))
		{
			return;
		}

		float smoothSpeed = m_ProgressSmoothSpeed > 0.01f
			? m_ProgressSmoothSpeed
			: m_DefaultProgressSmoothSpeed;

		m_DisplayedProgress = Mathf.MoveTowards(
			m_DisplayedProgress,
			m_TargetProgress,
			smoothSpeed * Time.unscaledDeltaTime);

		ApplyFillAmount(m_DisplayedProgress);
	}

	private void ApplyFillAmount(float value)
	{
		if (m_ProgressFillImage != null)
		{
			m_ProgressFillImage.fillAmount = Mathf.Clamp01(value);
		}
	}

	private void UpdateWaveText()
	{
		if (m_StatusText == null ||
			!m_StatusText.gameObject.activeInHierarchy ||
			string.IsNullOrEmpty(m_StatusText.text))
		{
			return;
		}

		TMP_TextInfo textInfo = m_StatusText.textInfo;
		int characterCount = textInfo.characterCount;
		if (characterCount <= 0)
		{
			m_StatusText.ForceMeshUpdate();
			characterCount = m_StatusText.textInfo.characterCount;
			if (characterCount <= 0)
			{
				return;
			}
		}

		float amplitude = m_WaveAmplitude > 0.01f ? m_WaveAmplitude : m_DefaultWaveAmplitude;
		float speed = m_WaveSpeed > 0.01f ? m_WaveSpeed : m_DefaultWaveSpeed;
		float width = m_WaveWidth > 0.1f ? m_WaveWidth : m_DefaultWaveWidth;
		float interval = m_WaveInterval > 0.001f ? m_WaveInterval : m_DefaultWaveInterval;

		float travelDistance = Mathf.Max(0, characterCount - 1) + (width * 2f);
		float travelDuration = travelDistance / speed;
		float cycleDuration = travelDuration + interval;
		float elapsed = Mathf.Max(0f, Time.unscaledTime - m_WaveStartTime);
		float cycleTime = cycleDuration > 0.001f ? elapsed % cycleDuration : 0f;

		if (cycleTime > travelDuration)
		{
			if (!m_IsInWavePause)
			{
				m_IsInWavePause = true;
				m_StatusText.ForceMeshUpdate();
			}
			return;
		}

		m_IsInWavePause = false;
		m_StatusText.ForceMeshUpdate();
		textInfo = m_StatusText.textInfo;
		characterCount = textInfo.characterCount;

		float waveCenter = -width + (cycleTime * speed);

		for (int i = 0; i < characterCount; i++)
		{
			TMP_CharacterInfo charInfo = textInfo.characterInfo[i];
			if (!charInfo.isVisible)
			{
				continue;
			}

			float distance = Mathf.Abs(i - waveCenter);
			if (distance >= width)
			{
				continue;
			}

			float normalizedDist = distance / width;
			float weight = 0.5f * (1f + Mathf.Cos(normalizedDist * Mathf.PI));
			float offsetY = weight * amplitude;

			int materialIndex = charInfo.materialReferenceIndex;
			int vertexIndex = charInfo.vertexIndex;
			Vector3[] vertices = textInfo.meshInfo[materialIndex].vertices;
			if (vertices == null || vertexIndex + 3 >= vertices.Length)
			{
				continue;
			}

			vertices[vertexIndex + 0].y += offsetY;
			vertices[vertexIndex + 1].y += offsetY;
			vertices[vertexIndex + 2].y += offsetY;
			vertices[vertexIndex + 3].y += offsetY;
		}

		m_StatusText.UpdateVertexData(TMP_VertexDataUpdateFlags.Vertices);
	}

	private void ResetTextVertices()
	{
		if (m_StatusText != null && m_StatusText.gameObject.activeInHierarchy)
		{
			m_StatusText.ForceMeshUpdate();
		}
	}
}
