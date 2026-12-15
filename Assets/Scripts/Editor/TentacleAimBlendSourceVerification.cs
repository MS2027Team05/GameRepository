using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 元クリップをプレイヤー階層で再生した姿勢と派生クリップの姿勢を、同じ座標で照合します。
/// </summary>
public static class TentacleAimBlendSourceVerification
{
	public static float Verify(Animator source, TentacleAimBlendBaker.Result result, PlayerAnimationCatalog catalog, bool hasBall)
	{
		float maxError = 0f;
		Vector2[] inputs = { Vector2.zero, Vector2.up, Vector2.down, Vector2.left, Vector2.right };
		for (int direction = 0; direction < inputs.Length; direction++)
		{
			GameObject original = Object.Instantiate(source.gameObject), converted = Object.Instantiate(source.gameObject);
			Mesh originalPose = new Mesh(), convertedPose = new Mesh();
			try
			{
				original.hideFlags = HideFlags.HideAndDontSave; converted.hideFlags = HideFlags.HideAndDontSave;
				original.SetActive(true); converted.SetActive(true);
				Animator originalAnimator = original.GetComponent<Animator>();
				originalAnimator.runtimeAnimatorController = null; originalAnimator.enabled = false;
				SkinnedMeshRenderer originalRenderer = Renderer(original);
				UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(TentacleAimBlendBaker.SourcePath(direction, hasBall));
				Mesh originalMesh = assets.OfType<Mesh>().Single();
				AnimationClip originalClip = assets.OfType<AnimationClip>().Single(clip => !clip.name.StartsWith("__preview__", StringComparison.Ordinal));
				originalRenderer.sharedMesh = originalMesh;
				int[] map = direction == 0 ? Enumerable.Range(0, result.Mesh.vertexCount).ToArray() : TentacleVertexMapBuilder.Build(result.Mesh, originalMesh);
				Animator animator = converted.GetComponent<Animator>();
				animator.enabled = true; animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; animator.Rebind(); animator.Update(0f);
				TentacleMeshController controller = converted.GetComponent<TentacleMeshController>();
				typeof(TentacleMeshController).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null);
				SkinnedMeshRenderer renderer = Renderer(converted);
				PlayerAnimationPlayback playback = new PlayerAnimationPlayback(animator, true);
				PlayerAnimationState state = new PlayerAnimationState { m_Animation = EPlayerAnimation.SpecialMoveStandby, m_Version = 1 };
				foreach (float phase in new[] { 0f, 0.25f, 0.5f, 0.75f })
				{
					originalClip.SampleAnimation(original, phase * originalClip.length);
					TentacleAimBlendBaker.Normalize(originalRenderer);
					originalRenderer.BakeMesh(originalPose, false);
					playback.SetAimBlendInput(inputs[direction]);
					playback.Evaluate(playback.Render(0, state, catalog, phase * catalog.Get(state.m_Animation).GetDuration(hasBall), true, hasBall));
					controller.RefreshMesh(); renderer.BakeMesh(convertedPose, false);
					Vector3[] originalVertices = originalPose.vertices, convertedVertices = convertedPose.vertices;
					Matrix4x4 originalSpace = original.transform.worldToLocalMatrix * originalRenderer.transform.localToWorldMatrix;
					Matrix4x4 convertedSpace = converted.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
					for (int vertex = 0; vertex < convertedVertices.Length; vertex++)
					{
						float error = Vector3.Distance(originalSpace.MultiplyPoint3x4(originalVertices[map[vertex]]), convertedSpace.MultiplyPoint3x4(convertedVertices[vertex]));
						maxError = Mathf.Max(maxError, error);
						if (error > 0.0002f) throw new InvalidOperationException($"元クリップとの座標に差があります: direction={direction}, phase={phase}, vertex={vertex}, error={error}");
					}
				}
			}
			finally { Object.DestroyImmediate(original); Object.DestroyImmediate(converted); Object.DestroyImmediate(originalPose); Object.DestroyImmediate(convertedPose); }
		}
		return maxError;
	}

	private static SkinnedMeshRenderer Renderer(GameObject actor)
	{
		return (SkinnedMeshRenderer)typeof(TentacleMeshController).GetField("m_Renderer", BindingFlags.Instance | BindingFlags.NonPublic)
			.GetValue(actor.GetComponent<TentacleMeshController>());
	}
}
