using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// 身体2モデルで所持・非所持の方向ブレンドを実際のAnimatorで検証します。
/// </summary>
public static class PlayerAimBlendVerification
{
	private const BindingFlags m_PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

	[MenuItem("Tools/Animation/Verify Player Aim Blend")]
	public static void Run()
	{
		try
		{
			PlayerAnimationCatalog catalog = AssetDatabase.LoadAssetAtPath<PlayerAnimationCatalog>("Assets/Animation/PlayerAnimationCatalog.asset");
			Require(catalog != null && catalog.AimBlendSettings != null && catalog.AimBlendSettings.IsConfigured, "方向差分の参照が有効であること");
			PlayerAnimationCatalogSynchronizer.Synchronize(catalog);
			AnimatorController controller = (AnimatorController)catalog.BodyController;
			AnimatorState standby = controller.layers[0].stateMachine.states.Single(child => child.state.name == "SpecialMoveStandby").state;
			BlendTree tree = standby.motion as BlendTree;
			Require(tree != null && tree.children.Length == 5, "中央と前後左右のBlend Treeが作成されること");
			Require(!PlayerAimBlendTreeSynchronizer.Synchronize(controller, standby, catalog.Get(EPlayerAnimation.SpecialMoveStandby).BodyClip, catalog.AimBlendSettings), "同期の再実行で変更が発生しないこと");
			GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player.prefab");
			SerializedObject player = new SerializedObject(prefab.GetComponent<PlayerAnimationController>());
			SerializedProperty animators = player.FindProperty("m_Animators");
			for (int index = 0; index < animators.arraySize; index++)
			{
				Animator source = (Animator)animators.GetArrayElementAtIndex(index).objectReferenceValue;
				ValidateAnimator(source, catalog, false);
				if (catalog.GetAimBlendSettings(false, true) != null) ValidateAnimator(source, catalog, true);
			}
			ValidateInput(catalog);
			Debug.Log("AIM_BLEND_VERIFICATION_PASSED: 身体2モデルの中央・4方向・4斜め・浅い入力・位相継続・所持用待機、入力の正規化と解除を確認しました。");
			System.IO.File.WriteAllText("Logs/CodexAimBlendVerificationResult.txt", "PASSED");
		}
		catch (Exception exception)
		{
			Debug.LogException(exception);
			System.IO.File.WriteAllText("Logs/CodexAimBlendVerificationResult.txt", exception.ToString());
			if (Application.isBatchMode) EditorApplication.Exit(1);
		}
	}

	private static void ValidateAnimator(Animator source, PlayerAnimationCatalog catalog, bool hasBall)
	{
		GameObject clone = Object.Instantiate(source.gameObject);
		try
		{
			clone.SetActive(true);
			Animator animator = clone.GetComponent<Animator>();
			animator.enabled = true;
			animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
			animator.Rebind();
			animator.Update(0f);
			PlayerAimBlendSettings settings = catalog.GetAimBlendSettings(false, hasBall);
			foreach (AnimationClip clip in new[] { settings.Forward, settings.Backward, settings.Left, settings.Right })
			{
				foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(clip))
				{
					Require(string.IsNullOrEmpty(binding.path) || clone.transform.Find(binding.path) != null,
						"差分のカーブ参照が身体モデルに存在すること: " + clone.name + " / " + binding.path);
				}
			}
			PlayerAnimationPlayback playback = new PlayerAnimationPlayback(animator, false);
			PlayerAnimationState state = new PlayerAnimationState { m_Animation = EPlayerAnimation.SpecialMoveStandby, m_Version = 1 };
			Vector2[] inputs = { Vector2.zero, Vector2.up, Vector2.down, Vector2.left, Vector2.right,
				new Vector2(1f, 1f).normalized, new Vector2(-1f, 1f).normalized,
				new Vector2(1f, -1f).normalized, new Vector2(-1f, -1f).normalized };
			PlayerAnimationDefinition definition = catalog.Get(EPlayerAnimation.SpecialMoveStandby);
			definition.GetBinding(false, hasBall, out _, out AnimationClip center);
			AnimationClip[] expected = { center, settings.Forward, settings.Backward, settings.Left, settings.Right };
			ValidateBackwardLoop(animator, playback, state, catalog, center.length, hasBall);
			for (int index = 0; index < inputs.Length; index++)
			{
				playback.SetAimBlendInput(inputs[index]);
				playback.Evaluate(playback.Render(0, state, catalog, 0.25d * center.length, false, hasBall));
				AnimatorClipInfo[] clips = animator.GetCurrentAnimatorClipInfo(0);
				if (index < 5)
					Require(Weight(clips, expected[index]) > 0.99f, "中央または単方向が選ばれること: " + index);
				else
				{
					AnimationClip vertical = inputs[index].y > 0f ? settings.Forward : settings.Backward;
					AnimationClip horizontal = inputs[index].x > 0f ? settings.Right : settings.Left;
					Require(Mathf.Abs(Weight(clips, vertical) - 0.5f) < 0.01f && Mathf.Abs(Weight(clips, horizontal) - 0.5f) < 0.01f,
						"斜め入力で隣接2方向が均等に混ざること: " + index);
				}
				Require(Mathf.Abs(animator.GetCurrentAnimatorStateInfo(0).normalizedTime - 0.25f) < 0.01f, "方向変更で位相がリセットされないこと");
			}
			playback.SetAimBlendInput(Vector2.up * 0.25f);
			playback.Evaluate(playback.Render(0, state, catalog, center.length * 1.5d, false, hasBall));
			Require(Weight(animator.GetCurrentAnimatorClipInfo(0), center) > 0f, "浅い入力には中央待機が混ざること");
			Require(Mathf.Abs(animator.GetCurrentAnimatorStateInfo(0).normalizedTime - 0.5f) < 0.01f, "待機の共通時間軸でループすること");
			playback.Evaluate(playback.Render(0, state, catalog, center.length * 1.5d, false, !hasBall));
			definition.GetBinding(false, !hasBall, out string statePath, out _);
			Require(animator.GetCurrentAnimatorStateInfo(0).fullPathHash == Animator.StringToHash(statePath), "所持状態に応じて待機が切り替わること");
		}
		finally
		{
			Object.DestroyImmediate(clone);
		}
	}

	private static void ValidateInput(PlayerAnimationCatalog original)
	{
		GameObject actor = new GameObject("入力検証");
		PlayerAnimationCatalog catalog = Object.Instantiate(original);
		PlayerAimBlendSettings settings = Object.Instantiate(original.AimBlendSettings);
		try
		{
			SerializedObject serializedSettings = new SerializedObject(settings);
			serializedSettings.FindProperty("m_InputBlendDuration").floatValue = 0f;
			serializedSettings.ApplyModifiedPropertiesWithoutUndo();
			SerializedObject serializedCatalog = new SerializedObject(catalog);
			serializedCatalog.FindProperty("m_AimBlendSettings").objectReferenceValue = settings;
			serializedCatalog.ApplyModifiedPropertiesWithoutUndo();
			PlayerInputReceiver receiver = actor.AddComponent<PlayerInputReceiver>();
			PlayerAnimationController animation = actor.AddComponent<PlayerAnimationController>();
			typeof(PlayerAnimationController).GetField("m_AnimationCatalog", m_PrivateInstance).SetValue(animation, catalog);
			typeof(PlayerAnimationController).GetField("m_AimInputReceiver", m_PrivateInstance).SetValue(animation, receiver);
			PlayerAnimationState[] states = (PlayerAnimationState[])typeof(PlayerAnimationController).GetField("m_States", m_PrivateInstance).GetValue(animation);
			states[(int)EPlayerAnimationChannel.SpecialMove] = new PlayerAnimationState { m_Animation = EPlayerAnimation.SpecialMoveStandby };
			typeof(PlayerInputReceiver).GetProperty("MoveInput").GetSetMethod(true).Invoke(receiver, new object[] { new Vector2(1f, 1f) });
			MethodInfo update = typeof(PlayerAnimationController).GetMethod("UpdateAimBlend", m_PrivateInstance);
			FieldInfo rendered = typeof(PlayerAnimationController).GetField("m_RenderedAimInput", m_PrivateInstance);
			update.Invoke(animation, null);
			Require(((Vector2)rendered.GetValue(animation) - new Vector2(1f, 1f).normalized).sqrMagnitude < 0.0001f, "キーボード斜め入力を単位円内に制限すること");
			states[(int)EPlayerAnimationChannel.SpecialMove] = default;
			update.Invoke(animation, null);
			Require((Vector2)rendered.GetValue(animation) == Vector2.zero, "特殊移動待機の終了で方向入力を解除すること");
		}
		finally
		{
			Object.DestroyImmediate(actor);
			Object.DestroyImmediate(catalog);
			Object.DestroyImmediate(settings);
		}
	}

	private static void ValidateBackwardLoop(Animator animator, PlayerAnimationPlayback playback,
		PlayerAnimationState state, PlayerAnimationCatalog catalog, float duration, bool hasBall)
	{
		Transform joints = animator.transform.Find("Rig:rig/Rig:jnt_org/Rig:Loot_jnt");
		Require(joints != null, "後退時に補正するボーン階層が存在すること");
		Transform spine = joints.Find("Rig:spine_C0_0_jnt");
		Transform tentacle = joints.Find("Rig:Join_Tentacl_01");
		Transform device = joints.Find("Rig:Join_Device_Body_01");
		Require(spine != null && tentacle != null && device != null, "後退時の背骨と取り付け位置が存在すること");
		Vector2[] inputs = { Vector2.down, new Vector2(-1f, -1f).normalized, new Vector2(1f, -1f).normalized };
		foreach (Vector2 input in inputs)
		{
			playback.SetAimBlendInput(input);
			playback.Evaluate(playback.Render(0, state, catalog, 0.999d * duration, true, hasBall));
			Vector3 end = new Vector3(spine.localPosition.z, tentacle.localPosition.z, device.localPosition.z);
			playback.Evaluate(playback.Render(0, state, catalog, 1.001d * duration, true, hasBall));
			Vector3 start = new Vector3(spine.localPosition.z, tentacle.localPosition.z, device.localPosition.z);
			Vector3 distance = start - end;
			Require(Mathf.Abs(distance.x) < 0.02f && Mathf.Abs(distance.y) < 0.02f && Mathf.Abs(distance.z) < 0.02f,
				$"後ろ・斜め後ろのループ境界で位置が跳ねないこと: {animator.name}, {input}, 前後の差={distance.ToString("F4")}");
			Debug.Log($"AIM_BACKWARD_LOOP: {animator.name}, hasBall={hasBall}, input={input}, 前後の差={distance.ToString("F4")}");
		}
	}

	private static float Weight(AnimatorClipInfo[] clips, AnimationClip clip)
	{
		return clips.Where(info => info.clip == clip).Sum(info => info.weight);
	}

	private static void Require(bool condition, string message)
	{
		if (!condition) throw new InvalidOperationException(message);
	}
}
