using System;
using System.Collections;
using UnityEngine;

namespace GAT
{
	public sealed class DoorAnimation : MonoBehaviour
	{
		[SerializeField]
		private Transform rotatingTransform;

		[SerializeField]
		private Vector3 closedLocalEulerAngles;

		[SerializeField]
		private Vector3 openLocalEulerAngles;

		[SerializeField]
		[Min(0f)]
		private float duration = 0.5f;

		[SerializeField]
		private AnimationCurve rotationCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

		private Coroutine animationRoutine;

		private Action completion;

		public void Play(bool opening, Action onComplete)
		{
			CancelCurrentAnimation();
			completion = onComplete;
			Transform transform = ((rotatingTransform != null) ? rotatingTransform : base.transform);
			bool flag = transform == base.transform;
			Quaternion baseWorldRotation = (flag ? transform.rotation : Quaternion.identity);
			Quaternion quaternion = Quaternion.Euler(opening ? closedLocalEulerAngles : openLocalEulerAngles);
			Quaternion quaternion2 = Quaternion.Euler(opening ? openLocalEulerAngles : closedLocalEulerAngles);
			SetRotation(transform, quaternion, flag, baseWorldRotation);
			if (duration <= 0f)
			{
				SetRotation(transform, quaternion2, flag, baseWorldRotation);
				InvokeCompletion();
			}
			else
			{
				animationRoutine = StartCoroutine(Animate(transform, quaternion, quaternion2, flag, baseWorldRotation));
			}
		}

		private IEnumerator Animate(Transform target, Quaternion startRotation, Quaternion targetRotation, bool rotatesRoot, Quaternion baseWorldRotation)
		{
			float elapsed = 0f;
			while (elapsed < duration)
			{
				elapsed += Time.deltaTime;
				float num = Mathf.Clamp01(elapsed / duration);
				float t = ((rotationCurve != null) ? rotationCurve.Evaluate(num) : num);
				SetRotation(target, Quaternion.Slerp(startRotation, targetRotation, t), rotatesRoot, baseWorldRotation);
				yield return null;
			}
			SetRotation(target, targetRotation, rotatesRoot, baseWorldRotation);
			animationRoutine = null;
			InvokeCompletion();
		}

		private static void SetRotation(Transform target, Quaternion rotation, bool rotatesRoot, Quaternion baseWorldRotation)
		{
			if (rotatesRoot)
			{
				target.rotation = baseWorldRotation * rotation;
			}
			else
			{
				target.localRotation = rotation;
			}
		}

		private void CancelCurrentAnimation()
		{
			if (animationRoutine != null)
			{
				StopCoroutine(animationRoutine);
			}
			animationRoutine = null;
			completion = null;
		}

		private void InvokeCompletion()
		{
			Action action = completion;
			completion = null;
			action?.Invoke();
		}

		private void OnDestroy()
		{
			CancelCurrentAnimation();
		}
	}
}
