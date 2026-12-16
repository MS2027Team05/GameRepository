using UnityEngine;

/// <summary>
/// モデル・動作によらないAnimator操作。遷移条件や通信の判断は行いません。
/// </summary>
public sealed class PlayerAnimationPlayback
{
	private struct LayerState { public PlayerAnimationState m_State; public int m_StateHash; public bool m_Active; }
	private readonly Animator m_Animator;
	private readonly bool m_Tentacle;
	private LayerState[] m_States;
	private bool m_WasActive;
	private RuntimeAnimatorController m_ParameterController;
	private bool m_HasAimBlendParameters;
	private Vector2 m_AimBlendInput;
	public Animator Animator => m_Animator;
	public bool IsActive => m_Animator != null && m_Animator.isActiveAndEnabled && m_Animator.runtimeAnimatorController != null;
	public PlayerAnimationPlayback(Animator animator, bool tentacle)
	{
		m_Animator = animator; m_Tentacle = tentacle;
	}
	public bool SetAimBlendInput(Vector2 input)
	{
		if (!IsActive) return false;
		if (m_ParameterController != m_Animator.runtimeAnimatorController)
		{
			m_ParameterController = m_Animator.runtimeAnimatorController;
			bool horizontal = false, vertical = false;
			foreach (AnimatorControllerParameter parameter in m_Animator.parameters)
			{
				if (parameter.type != AnimatorControllerParameterType.Float) continue;
				horizontal |= parameter.nameHash == PlayerAimBlendSettings.HorizontalHash;
				vertical |= parameter.nameHash == PlayerAimBlendSettings.VerticalHash;
			}
			m_HasAimBlendParameters = horizontal && vertical;
			m_WasActive = false;
		}
		if (!m_HasAimBlendParameters || (m_WasActive && m_AimBlendInput == input)) return false;
		m_AimBlendInput = input;
		m_Animator.SetFloat(PlayerAimBlendSettings.HorizontalHash, input.x);
		m_Animator.SetFloat(PlayerAimBlendSettings.VerticalHash, input.y);
		return true;
	}
	public bool Render(int layer, PlayerAnimationState state, PlayerAnimationCatalog catalog, double now, bool force, bool hasBall = false)
	{
		if (!IsActive || layer < 0) return false;
		// 非表示モデルはAnimatorが未初期化のため、表示時に一度だけレイヤー情報を取得します。
		int count = m_Animator.layerCount;
		if (m_States == null || m_States.Length != count)
		{
			m_States = new LayerState[count];
			m_WasActive = false;
		}
		if (layer >= m_States.Length) return false;
		PlayerAnimationDefinition definition = catalog != null ? catalog.Get(state.m_Animation) : null;
		string path = null;
		AnimationClip clip = null;
		definition?.GetBinding(m_Tentacle, hasBall, out path, out clip);
		bool enabled = definition != null && !string.IsNullOrEmpty(path);
		int hash = enabled ? Animator.StringToHash(path) : 0;
		enabled &= hash != 0 && m_Animator.HasState(layer, hash);
		bool changed = !m_WasActive || m_States[layer].m_Active != enabled || !m_States[layer].m_State.Equals(state) || m_States[layer].m_StateHash != hash;
		if (layer > 0) m_Animator.SetLayerWeight(layer, enabled ? 1f : 0f);
		m_States[layer].m_Active = enabled; m_States[layer].m_State = state;
		m_States[layer].m_StateHash = hash;
		if (!enabled) return changed;
		// プレイヤーと触手で素材の長さが違っても、動作の段階は同じ時間軸で進めます。
		float duration = definition.GetDuration(hasBall);
		float normalized = duration > 0f ? (float)(state.Elapsed(now) / duration) : 0f;
		// 触手の非ループ素材にも、共通定義のループ指定を適用します。
		bool manualLoop = definition.Loop && clip != null && !clip.isLooping;
		bool alignDuration = clip != null && !Mathf.Approximately(clip.length, duration);
		// 方向差分も、動作の共通時間で同じ位相をサンプルします。
		PlayerAimBlendSettings blendSettings = catalog.GetAimBlendSettings(m_Tentacle, hasBall);
		bool directionalBlend = definition.TryGetAcquisitionBlend(m_Tentacle, out _, out _) ||
			(state.m_Animation == EPlayerAnimation.SpecialMoveStandby && blendSettings != null && blendSettings.IsConfigured);
		normalized = definition.Loop ? normalized % 1f : Mathf.Clamp01(normalized);
		bool wrongState = m_Animator.GetCurrentAnimatorStateInfo(layer).fullPathHash != hash &&
			(!m_Animator.IsInTransition(layer) || m_Animator.GetNextAnimatorStateInfo(layer).fullPathHash != hash);
		if (!changed && !force && !manualLoop && !alignDuration && !directionalBlend && !wrongState) return false;
		if (changed && m_WasActive && !force && definition.BlendDuration > 0f && duration > 0f)
			m_Animator.CrossFade(hash, definition.BlendDuration / duration, layer, normalized);
		else m_Animator.Play(hash, layer, normalized);
		return true;
	}
	public void Evaluate(bool changed)
	{
		if (IsActive && changed) m_Animator.Update(0f);
		m_WasActive = IsActive;
	}
}
