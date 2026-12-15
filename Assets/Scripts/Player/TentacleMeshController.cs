using UnityEngine;

/// <summary>
/// 触手の再生ステートにメッシュを合わせ、対応するBlendShapeで変形を評価します。
/// </summary>
[DefaultExecutionOrder(100)]
[DisallowMultipleComponent]
public sealed class TentacleMeshController : MonoBehaviour
{
	[SerializeField] private Animator m_Animator;
	[SerializeField] private SkinnedMeshRenderer m_Renderer;
	[SerializeField] private TentacleMeshSettings m_Settings;

	private AnimatorStateInfo[] m_LayerStates;
	private float[] m_LayerWeights;
	private int m_CatchLayer;
	private int m_LastStateHash;
	private bool m_HasAppliedState;
	private bool m_HasMeshForState;
	private bool m_NormalizeBlendShapeWeights;
	private AnimationCurve m_Visibility;
	private float m_VisibilityClipLength;
	private struct ParameterSnapshot
	{
		public AnimatorControllerParameter m_Parameter;
		public float m_Float;
		public int m_Int;
		public bool m_Bool;
	}
	private RuntimeAnimatorController m_ParameterSource;
	private ParameterSnapshot[] m_Parameters;

	private void Awake()
	{
		if (m_Animator == null) return;
		m_CatchLayer = m_Animator.GetLayerIndex("Catch Layer");
		m_LayerStates = new AnimatorStateInfo[m_Animator.layerCount];
		m_LayerWeights = new float[m_Animator.layerCount];
	}

	private void OnEnable() => m_HasAppliedState = false;

	private void LateUpdate() => RefreshMesh();

	/// <summary>
	/// アニメーション評価後に呼び出し、再生位置を保ったままメッシュを切り替えます。
	/// </summary>
	public void RefreshMesh()
	{
		if (m_Animator == null || m_Renderer == null || m_Settings == null ||
			!m_Animator.isActiveAndEnabled || m_LayerStates == null) return;
		int layer = m_CatchLayer >= 0 && m_Animator.GetLayerWeight(m_CatchLayer) > 0f ? m_CatchLayer : 0;
		AnimatorStateInfo current = m_Animator.GetCurrentAnimatorStateInfo(layer);
		int stateHash = current.fullPathHash;
		if (m_HasAppliedState && m_LastStateHash == stateHash)
		{
			if (!m_HasMeshForState) m_Renderer.enabled = false;
			else
			{
				ApplyVisibility(current);
				NormalizeBlendShapeWeights();
			}
			return;
		}
		m_LastStateHash = stateHash;
		m_HasAppliedState = true;

		m_HasMeshForState = m_Settings.TryGetMesh(stateHash, out Mesh mesh, out Bounds localBounds, out m_NormalizeBlendShapeWeights,
			out m_Visibility, out m_VisibilityClipLength);
		if (!m_HasMeshForState)
		{
			m_Renderer.enabled = false;
			return;
		}

		m_Renderer.enabled = true;
		if (m_Renderer.sharedMesh != mesh)
		{
			for (int index = 0; index < m_LayerStates.Length; index++)
			{
				m_LayerStates[index] = m_Animator.GetCurrentAnimatorStateInfo(index);
				m_LayerWeights[index] = m_Animator.GetLayerWeight(index);
			}
			// 古い変形先を解除してから、異なる数のBlendShapeを持つメッシュへ切り替えます。
			RuntimeAnimatorController controller = m_Animator.runtimeAnimatorController;
			CaptureParameters(controller);
			m_Animator.runtimeAnimatorController = null;
			m_Renderer.sharedMesh = mesh;
			m_Animator.runtimeAnimatorController = controller;
			RestoreParameters();
			for (int index = 0; index < m_LayerStates.Length; index++)
			{
				m_Animator.SetLayerWeight(index, m_LayerWeights[index]);
				AnimatorStateInfo state = m_LayerStates[index];
				if (state.fullPathHash != 0)
					m_Animator.Play(state.fullPathHash, index, state.normalizedTime);
			}
			m_Animator.Update(0f);
		}
		m_Renderer.localBounds = localBounds;
		ApplyVisibility(current);
		NormalizeBlendShapeWeights();
	}

	private void ApplyVisibility(AnimatorStateInfo state)
	{
		if (m_Visibility == null || m_VisibilityClipLength <= 0f) return;
		// FBXのRenderer表示キーを、メッシュの変形と同じ再生位置で反映します。
		float phase = state.loop ? Mathf.Repeat(state.normalizedTime, 1f) : Mathf.Clamp01(state.normalizedTime);
		bool visible = m_Visibility.Evaluate(phase * m_VisibilityClipLength) >= 0.5f;
		if (m_Renderer.enabled != visible) m_Renderer.enabled = visible;
	}

	private void CaptureParameters(RuntimeAnimatorController controller)
	{
		if (m_ParameterSource != controller || m_Parameters == null)
		{
			m_ParameterSource = controller;
			AnimatorControllerParameter[] parameters = m_Animator.parameters;
			m_Parameters = new ParameterSnapshot[parameters.Length];
			for (int index = 0; index < parameters.Length; index++) m_Parameters[index].m_Parameter = parameters[index];
		}
		for (int index = 0; index < m_Parameters.Length; index++)
		{
			AnimatorControllerParameter parameter = m_Parameters[index].m_Parameter;
			switch (parameter.type)
			{
				case AnimatorControllerParameterType.Float: m_Parameters[index].m_Float = m_Animator.GetFloat(parameter.nameHash); break;
				case AnimatorControllerParameterType.Int: m_Parameters[index].m_Int = m_Animator.GetInteger(parameter.nameHash); break;
				case AnimatorControllerParameterType.Bool: m_Parameters[index].m_Bool = m_Animator.GetBool(parameter.nameHash); break;
			}
		}
	}

	private void RestoreParameters()
	{
		// メッシュ再設定でも方向ブレンドを保ち、最初の1フレームだけ中央へ戻ることを防ぎます。
		foreach (ParameterSnapshot snapshot in m_Parameters)
		{
			switch (snapshot.m_Parameter.type)
			{
				case AnimatorControllerParameterType.Float: m_Animator.SetFloat(snapshot.m_Parameter.nameHash, snapshot.m_Float); break;
				case AnimatorControllerParameterType.Int: m_Animator.SetInteger(snapshot.m_Parameter.nameHash, snapshot.m_Int); break;
				case AnimatorControllerParameterType.Bool: m_Animator.SetBool(snapshot.m_Parameter.nameHash, snapshot.m_Bool); break;
			}
		}
	}

	private void NormalizeBlendShapeWeights()
	{
		if (!m_NormalizeBlendShapeWeights || m_Renderer.sharedMesh == null) return;
		int count = m_Renderer.sharedMesh.blendShapeCount;
		float total = 0f;
		for (int index = 0; index < count; index++) total += m_Renderer.GetBlendShapeWeight(index);
		if (total <= Mathf.Epsilon || Mathf.Approximately(total, 100f)) return;

		// 元の形状同士の比率を保ち、補間で増えた変形量だけを抑えます。
		float scale = 100f / total;
		for (int index = 0; index < count; index++)
			m_Renderer.SetBlendShapeWeight(index, m_Renderer.GetBlendShapeWeight(index) * scale);
	}
}
