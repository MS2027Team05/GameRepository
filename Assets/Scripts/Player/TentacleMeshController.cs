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
		int stateHash = m_Animator.GetCurrentAnimatorStateInfo(layer).fullPathHash;
		if (m_HasAppliedState && m_LastStateHash == stateHash)
		{
			if (!m_HasMeshForState) m_Renderer.enabled = false;
			else NormalizeBlendShapeWeights();
			return;
		}
		m_LastStateHash = stateHash;
		m_HasAppliedState = true;

		m_HasMeshForState = m_Settings.TryGetMesh(stateHash, out Mesh mesh, out Bounds localBounds, out m_NormalizeBlendShapeWeights);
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
			m_Animator.runtimeAnimatorController = null;
			m_Renderer.sharedMesh = mesh;
			m_Animator.runtimeAnimatorController = controller;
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
		NormalizeBlendShapeWeights();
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
