using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 同期済みのスタン状態に合わせて、プレイヤーの背後で連番スプライトを再生します。
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerStunSpriteEffect : MonoBehaviour
{
	[SerializeField] private PlayerAnimationController m_AnimationController;
	[SerializeField] private PlayerNetworkProfile m_PlayerProfile;
	[SerializeField] private SpriteRenderer m_SpriteRenderer;
	[Tooltip("チーム別の連番が設定されていないときに使う共通の連番です。再生順に登録します。")]
	[SerializeField] private Sprite[] m_Frames;
	[Tooltip("相手が赤チームの場合に使う連番です。再生順に登録します。")]
	[SerializeField] private Sprite[] m_RedFrames;
	[Tooltip("相手が青チームの場合に使う連番です。再生順に登録します。")]
	[SerializeField] private Sprite[] m_BlueFrames;
	[Tooltip("1秒あたりに表示するコマ数です。")]
	[Min(1)]
	[SerializeField] private int m_FramesPerSecond;

	private void OnEnable()
	{
		RenderPipelineManager.beginCameraRendering += FaceCamera;
	}

	private void OnDisable()
	{
		RenderPipelineManager.beginCameraRendering -= FaceCamera;
		if (m_SpriteRenderer != null)
		{
			m_SpriteRenderer.sprite = null;
		}
	}

	private void LateUpdate()
	{
		if (m_SpriteRenderer == null)
		{
			return;
		}

		Sprite frame = null;
		if (m_FramesPerSecond > 0 &&
			m_AnimationController != null && m_AnimationController.TryGetStunElapsed(out double elapsed))
		{
			Sprite[] frames = GetFrames();
			if (frames != null && frames.Length > 0)
			{
				int frameIndex = (int)(Math.Floor(elapsed * m_FramesPerSecond) % frames.Length);
				frame = frames[frameIndex];
			}
		}

		if (m_SpriteRenderer.sprite != frame)
		{
			m_SpriteRenderer.sprite = frame;
		}
	}

	private Sprite[] GetFrames()
	{
		ETeamType ownTeam = m_PlayerProfile != null ? m_PlayerProfile.Team : ETeamType.None;
		Sprite[] opponentFrames = ownTeam switch
		{
			ETeamType.Red => m_BlueFrames,
			ETeamType.Blue => m_RedFrames,
			_ => null
		};
		return opponentFrames != null && opponentFrames.Length > 0 ? opponentFrames : m_Frames;
	}

	private void FaceCamera(ScriptableRenderContext context, Camera camera)
	{
		// プレイヤー視点と観戦視点で、それぞれの画面に正対させます。
		if (camera.cameraType == CameraType.Game && m_SpriteRenderer != null &&
			m_SpriteRenderer.enabled && m_SpriteRenderer.sprite != null)
		{
			m_SpriteRenderer.transform.rotation = camera.transform.rotation;
		}
	}
}
