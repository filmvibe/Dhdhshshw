using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class FadeUI : MonoBehaviour
	{
		private enum FadeState
		{
			Clear = 0,
			FadingToBlack = 1,
			Black = 2,
			FadingFromBlack = 3
		}

		[SerializeField]
		private CanvasGroup fadeCanvasGroup;

		[SerializeField]
		private float fadeToBlackDuration = 0.5f;

		[SerializeField]
		[Min(0f)]
		private float waitDuration = 1f;

		[SerializeField]
		[Min(0f)]
		private float waitBeforeFadeFromBlackDuration = 1f;

		private readonly List<Action> fadeToBlackCompletions = new List<Action>();

		private readonly List<Action> fadeFromBlackCompletions = new List<Action>();

		private FadeState state;

		private Coroutine fadeCoroutine;

		private void Awake()
		{
			if (fadeCanvasGroup == null)
			{
				fadeCanvasGroup = GetComponent<CanvasGroup>();
			}
			SetAlpha((state == FadeState.Black) ? 1f : 0f);
		}

		public void SetBlackImmediately()
		{
			if (fadeCanvasGroup == null)
			{
				fadeCanvasGroup = GetComponent<CanvasGroup>();
			}
			StopFadeCoroutine();
			fadeToBlackCompletions.Clear();
			fadeFromBlackCompletions.Clear();
			SetAlpha(1f);
			state = FadeState.Black;
		}

		public void FadeToBlack(Action onComplete, float speed = 1f)
		{
			if (onComplete != null)
			{
				fadeToBlackCompletions.Add(onComplete);
			}
			if (state != FadeState.FadingToBlack)
			{
				StopFadeCoroutine();
				if (state == FadeState.Black)
				{
					CompleteFadeToBlack();
					return;
				}
				state = FadeState.FadingToBlack;
				fadeCoroutine = StartCoroutine(FadeTo(1f, CompleteFadeToBlack, speed));
			}
		}

		public void FadeFromBlack(Action onComplete)
		{
			if (onComplete != null)
			{
				fadeFromBlackCompletions.Add(onComplete);
			}
			if (state != FadeState.FadingFromBlack && state != FadeState.FadingToBlack)
			{
				if (state == FadeState.Clear)
				{
					CompleteFadeFromBlack();
					return;
				}
				state = FadeState.FadingFromBlack;
				fadeCoroutine = StartCoroutine(FadeTo(0f, CompleteFadeFromBlack));
			}
		}

		public void Wait(Action onComplete)
		{
			fadeCoroutine = StartCoroutine(WaitThen(waitDuration, onComplete));
		}

		public void WaitBeforeFadeFromBlack(Action onComplete)
		{
			fadeCoroutine = StartCoroutine(WaitThen(waitBeforeFadeFromBlackDuration, onComplete));
		}

		private IEnumerator FadeTo(float targetAlpha, Action onComplete, float speed = 1f)
		{
			float initialAlpha = GetAlpha();
			float duration = Mathf.Max(0f, fadeToBlackDuration) / Mathf.Max(0.0001f, speed);
			float elapsed = 0f;
			while (elapsed < duration)
			{
				elapsed += Time.deltaTime;
				SetAlpha(Mathf.Lerp(initialAlpha, targetAlpha, elapsed / duration));
				yield return null;
			}
			SetAlpha(targetAlpha);
			fadeCoroutine = null;
			onComplete?.Invoke();
		}

		private IEnumerator WaitThen(float duration, Action onComplete)
		{
			float num = Mathf.Max(0f, duration);
			if (num > 0f)
			{
				yield return new WaitForSeconds(num);
			}
			fadeCoroutine = null;
			onComplete?.Invoke();
		}

		private void CompleteFadeToBlack()
		{
			state = FadeState.Black;
			InvokeCallbacks(fadeToBlackCompletions);
			if (state == FadeState.Black && fadeFromBlackCompletions.Count > 0)
			{
				state = FadeState.FadingFromBlack;
				fadeCoroutine = StartCoroutine(FadeTo(0f, CompleteFadeFromBlack));
			}
		}

		private void CompleteFadeFromBlack()
		{
			state = FadeState.Clear;
			InvokeCallbacks(fadeFromBlackCompletions);
		}

		private static void InvokeCallbacks(List<Action> callbacks)
		{
			if (callbacks.Count == 0)
			{
				return;
			}
			Action[] array = callbacks.ToArray();
			callbacks.Clear();
			for (int i = 0; i < array.Length; i++)
			{
				try
				{
					array[i]?.Invoke();
				}
				catch (Exception exception)
				{
					Debug.LogException(exception);
				}
			}
		}

		private void StopFadeCoroutine()
		{
			if (fadeCoroutine != null)
			{
				StopCoroutine(fadeCoroutine);
				fadeCoroutine = null;
			}
		}

		private float GetAlpha()
		{
			if (!(fadeCanvasGroup == null))
			{
				return fadeCanvasGroup.alpha;
			}
			return 0f;
		}

		private void SetAlpha(float alpha)
		{
			if (!(fadeCanvasGroup == null))
			{
				fadeCanvasGroup.alpha = Mathf.Clamp01(alpha);
			}
		}
	}
}
