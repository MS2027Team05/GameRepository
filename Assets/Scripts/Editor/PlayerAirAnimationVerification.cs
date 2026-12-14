using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 空中再発動の状態遷移、身体・触手の実再生、所持時の既存動作を検証します。
/// </summary>
public static class PlayerAirAnimationVerification
{
	private const BindingFlags m_PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

	[MenuItem("Tools/Animation/Verify Player Air Animations")]
	public static void Run()
	{
		try
		{
			PlayerAnimationCatalog catalog = AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
			Require(catalog != null, "カタログが存在すること");
			Require(catalog.Animations.Select(item => item.Animation).Distinct().Count() == catalog.Animations.Count, "カタログの同期IDが重複しないこと");
			GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player.prefab");
			SerializedObject player = new SerializedObject(prefab.GetComponent<PlayerAnimationController>());
			ValidateAnimators(player.FindProperty("m_Animators"), catalog, false);
			ValidateAnimators(player.FindProperty("m_TentacleAnimators"), catalog, true);
			ValidateTransitions(catalog);
			Debug.Log("AIR_ANIMATION_VERIFICATION_PASSED: 身体2モデル・触手2モデルのAir3動作、触手メッシュ、状態遷移、キャンセル・着地・所持時の分岐を確認しました。");
			WriteResult("PASSED");
		}
		catch (Exception exception)
		{
			Debug.LogException(exception);
			WriteResult(exception.ToString());
			if (Application.isBatchMode) EditorApplication.Exit(1);
		}
	}

	private static void ValidateAnimators(SerializedProperty animators, PlayerAnimationCatalog catalog, bool tentacle)
	{
		TentacleMeshSettings meshes = AssetDatabase.LoadAssetAtPath<TentacleMeshSettings>("Assets/Animation/TentacleMeshSettings.asset");
		EPlayerAnimation[] animations = { EPlayerAnimation.SpecialMoveAirAim, EPlayerAnimation.SpecialMoveAirStandby, EPlayerAnimation.SpecialMoveAirJump };
		for (int index = 0; index < animators.arraySize; index++)
		{
			Animator source = (Animator)animators.GetArrayElementAtIndex(index).objectReferenceValue;
			GameObject clone = Object.Instantiate(source.gameObject);
			try
			{
				clone.SetActive(true);
				Animator animator = clone.GetComponent<Animator>();
				animator.enabled = true;
				animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
				animator.Rebind();
				animator.Update(0f);
				TentacleMeshController meshController = clone.GetComponent<TentacleMeshController>();
				if (tentacle)
				{
					Require(meshController != null, "触手のメッシュ制御が存在すること");
					typeof(TentacleMeshController).GetMethod("Awake", m_PrivateInstance).Invoke(meshController, null);
				}
				PlayerAnimationPlayback playback = new PlayerAnimationPlayback(animator, tentacle);
				foreach (EPlayerAnimation animation in animations)
				{
					PlayerAnimationDefinition definition = catalog.Get(animation);
					Require(definition != null && definition.Duration > 0f, "Air動作に再生時間があること");
					definition.GetBinding(tentacle, false, out string path, out AnimationClip clip);
					Require(clip != null && animator.HasState(0, Animator.StringToHash(path)), "Air動作のステートとクリップが有効であること");
					foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(clip))
					{
						Require(string.IsNullOrEmpty(binding.path) || clone.transform.Find(binding.path) != null,
							$"Air素材の参照先がモデルに存在すること: {clone.name}/{binding.path}");
					}
					PlayerAnimationState state = new PlayerAnimationState { m_Animation = animation, m_Version = 1 };
					playback.Evaluate(playback.Render(0, state, catalog, definition.Duration * 0.5d, true));
					Require(animator.GetCurrentAnimatorStateInfo(0).fullPathHash == Animator.StringToHash(path), "対応するAirステートが再生されること");
					Require(animator.GetCurrentAnimatorClipInfo(0).Any(info => info.clip == clip && info.weight > 0.99f), "登録したAir素材が再生されること");
					if (tentacle)
					{
						meshController.RefreshMesh();
						Require(meshes.TryGetMesh(Animator.StringToHash(path), out Mesh mesh, out _, out _), "Air触手のメッシュが登録されていること");
						SkinnedMeshRenderer renderer = (SkinnedMeshRenderer)typeof(TentacleMeshController).GetField("m_Renderer", m_PrivateInstance).GetValue(meshController);
						string rendererPath = AnimationUtility.CalculateTransformPath(renderer.transform, clone.transform);
						EditorCurveBinding[] visibility = AnimationUtility.GetCurveBindings(clip).Where(binding =>
							binding.path == rendererPath && binding.propertyName == "m_Enabled" && typeof(Renderer).IsAssignableFrom(binding.type)).ToArray();
						bool expectedVisible = visibility.Length == 0 || AnimationUtility.GetEditorCurve(clip, visibility[0]).Evaluate(clip.length * 0.5f) >= 0.5f;
						Require(renderer.enabled == expectedVisible && renderer.sharedMesh == mesh,
							$"Air触手メッシュと素材の表示キーに一致すること: {clone.name}, {animation}, enabled={renderer.enabled}, expectedVisible={expectedVisible}, visibilityKeys={visibility.Length}");
						Debug.Log($"AIR_TENTACLE_SAMPLE: {animation}, model={index}, visible={renderer.enabled}, authoredVisibility={visibility.Length > 0}");
					}
					definition.GetBinding(tentacle, true, out string ballPath, out AnimationClip ballClip);
					Require(ballClip != null, "所持時の差し替えが設定されていること");
					playback.Evaluate(playback.Render(0, state, catalog, definition.Duration * 0.5d, true, true));
					Require(animator.GetCurrentAnimatorStateInfo(0).fullPathHash == Animator.StringToHash(ballPath), "途中で所持した場合は所持用ステートを優先すること");
				}
			}
			finally
			{
				Object.DestroyImmediate(clone);
			}
		}
	}

	private static void ValidateTransitions(PlayerAnimationCatalog catalog)
	{
		GameObject actor = new GameObject("空中再発動の遷移検証");
		try
		{
			PlayerAnimationController controller = actor.AddComponent<PlayerAnimationController>();
			typeof(PlayerAnimationController).GetField("m_AnimationCatalog", m_PrivateInstance).SetValue(controller, catalog);
			PlayerAnimationState[] states = (PlayerAnimationState[])typeof(PlayerAnimationController).GetField("m_States", m_PrivateInstance).GetValue(controller);
			int channel = (int)EPlayerAnimationChannel.SpecialMove;
			MethodInfo advance = typeof(PlayerAnimationController).GetMethod("AdvanceAnimations", m_PrivateInstance);
			Require(controller.BeginSpecialMoveAim() && states[channel].m_Animation == EPlayerAnimation.SpecialMoveAim, "地上では既存のAimを選ぶこと");
			controller.CancelSpecialMoveAnimation();
			Require(controller.BeginSpecialMoveAim(true) && states[channel].m_Animation == EPlayerAnimation.SpecialMoveAirAim, "空中ではAir Aimを選ぶこと");
			Require(controller.IsSpecialMoveAiming && !controller.IsSpecialMoveAimComplete, "Air Aimの終了前は確定を待つこと");
			states[channel].m_StartedAt = Time.timeAsDouble - catalog.GetDuration(EPlayerAnimation.SpecialMoveAirAim) - 0.01d;
			Require(controller.IsSpecialMoveAimComplete, "Air Aim自身の長さで終了を判定すること");
			advance.Invoke(controller, null);
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMoveAirStandby && controller.IsSpecialMoveAiming, "Air AimからAir Standbyへ移行すること");
			controller.PlaySpecialMoveAirJump();
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMoveAirJump, "再発動でAir Jumpを選ぶこと");
			states[channel].m_StartedAt = Time.timeAsDouble - catalog.GetDuration(EPlayerAnimation.SpecialMoveAirJump) - 0.01d;
			advance.Invoke(controller, null);
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMoveFall, "Air Jumpの終了後に既存Fallへ戻ること");
			controller.PlaySpecialMoveAirJump();
			controller.PlaySpecialMoveLanding();
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMovePassive, "Air Jump中の着地を優先すること");
			controller.CancelSpecialMoveAnimation();
			Require(states[channel].m_Animation == EPlayerAnimation.None, "Air動作もキャンセルできること");
			typeof(PlayerAnimationController).GetField("m_BallCarrier", m_PrivateInstance).SetValue(controller, new HeldBallCarrier());
			Require(controller.BeginSpecialMoveAim(true) && states[channel].m_Animation == EPlayerAnimation.SpecialMoveAim, "所持中は既存の構えを維持すること");
			controller.PlaySpecialMoveAirJump();
			Require(states[channel].m_Animation == EPlayerAnimation.SpecialMoveFall, "所持中の空中再発動は既存Fallへ戻ること");
		}
		finally
		{
			Object.DestroyImmediate(actor);
		}
	}

	private sealed class HeldBallCarrier : IBallCarrier
	{
		public bool HasBall => true;
		public bool IsPassCharging => false;
		public float PassChargeRatio => 0f;
		public bool IsPassChargeFull => false;
		public void ForceReleaseBall() { }
		public void Shoot(Vector3 direction) { }
		public void ShootAt(Vector3 targetPoint, Vector3 fallbackDirection) { }
		public void BeginPassCharge() { }
		public void UpdatePassCharge(float deltaTime) { }
		public void CancelPassCharge() { }
		public void ShootHoming(GameObject targetObject, ELockOnTargetType targetType) { }
	}

	private static void WriteResult(string result)
	{
		System.IO.Directory.CreateDirectory("Logs");
		System.IO.File.WriteAllText("Logs/CodexAirAnimationVerificationResult.txt", result);
	}

	private static void Require(bool condition, string message)
	{
		if (!condition) throw new InvalidOperationException(message);
	}
}
