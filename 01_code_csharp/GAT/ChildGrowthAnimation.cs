using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	public class ChildGrowthAnimation : MonoBehaviour
	{
		private const float MaxGrowthAnimationDuration = 5f;

		private const float GrowthSoundInterval = 0.1f;

		[SerializeField]
		private Texture2D childTexture;

		[SerializeField]
		private RawImage childImage;

		[SerializeField]
		private TMP_Text currentCountText;

		[SerializeField]
		private CanvasGroup canvasGroup;

		[SerializeField]
		private AudioClip growthAudioClip;

		[SerializeField]
		[Min(1f)]
		private int resolution = 1024;

		[SerializeField]
		[Min(0f)]
		private float growthInterval = 0.1f;

		[SerializeField]
		[Min(0f)]
		private float fadeInTime = 0.5f;

		[SerializeField]
		[Min(0f)]
		private float fadeOutTime = 0.5f;

		[SerializeField]
		[Min(0f)]
		private float plotRadius = 100f;

		private Coroutine animationCoroutine;

		private RenderTexture childRenderTexture;

		private void Awake()
		{
			CreateRenderTexture();
			SetAlpha(0f);
		}

		public void AnimateChildCounter(int childCount, Action onComplete)
		{
			if (animationCoroutine != null)
			{
				StopCoroutine(animationCoroutine);
			}
			ClearRenderTexture();
			animationCoroutine = StartCoroutine(AnimateChildCounterRoutine(Mathf.Max(0, childCount), onComplete));
		}

		private IEnumerator AnimateChildCounterRoutine(int childCount, Action onComplete)
		{
			yield return FadeTo(1f, fadeInTime);
			float currentGrowthInterval = CalculateGrowthInterval(childCount);
			float goldenAngle = MathF.PI * (3f - Mathf.Sqrt(5f));
			float circleSeed = UnityEngine.Random.value * MathF.PI * 2f;
			float nextGrowthSoundTime = Time.time;
			for (int currentCount = 1; currentCount <= childCount; currentCount++)
			{
				DrawChildImage(currentCount - 1, childCount, circleSeed, goldenAngle);
				if (currentCountText != null)
				{
					currentCountText.text = $"+{currentCount} children";
				}
				if (growthAudioClip != null && Time.time >= nextGrowthSoundTime)
				{
					World.soundManager?.PlayOneShot(growthAudioClip);
					nextGrowthSoundTime = Time.time + 0.1f;
				}
				if (currentCount < childCount)
				{
					yield return new WaitForSeconds(currentGrowthInterval);
				}
			}
			yield return new WaitForSeconds(1f);
			yield return FadeTo(0f, fadeOutTime);
			onComplete?.Invoke();
			UnityEngine.Object.Destroy(base.gameObject);
			animationCoroutine = null;
		}

		private float CalculateGrowthInterval(int childCount)
		{
			int num = Mathf.Max(1, childCount - 1);
			float b = 5f / (float)num;
			return Mathf.Min(Mathf.Max(0f, growthInterval), b);
		}

		private void CreateRenderTexture()
		{
			ReleaseRenderTexture();
			int num = Mathf.Max(1, resolution);
			RenderTextureDescriptor renderTextureDescriptor = new RenderTextureDescriptor(num, num, RenderTextureFormat.ARGB32, 0);
			renderTextureDescriptor.sRGB = true;
			renderTextureDescriptor.useMipMap = false;
			renderTextureDescriptor.autoGenerateMips = false;
			RenderTextureDescriptor desc = renderTextureDescriptor;
			childRenderTexture = new RenderTexture(desc)
			{
				name = "ChildGrowthAnimation",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp
			};
			childRenderTexture.Create();
			if (childImage != null)
			{
				childImage.texture = childRenderTexture;
				childImage.uvRect = new Rect(0f, 0f, 1f, 1f);
				childImage.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, num);
				childImage.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, num);
			}
			ClearRenderTexture();
		}

		private void ReleaseRenderTexture()
		{
			if (!(childRenderTexture == null))
			{
				if (childImage != null && childImage.texture == childRenderTexture)
				{
					childImage.texture = null;
				}
				childRenderTexture.Release();
				UnityEngine.Object.Destroy(childRenderTexture);
				childRenderTexture = null;
			}
		}

		private void ClearRenderTexture()
		{
			if (!(childRenderTexture == null))
			{
				RenderTexture active = RenderTexture.active;
				RenderTexture.active = childRenderTexture;
				GL.Clear(clearDepth: false, clearColor: true, Color.clear);
				RenderTexture.active = active;
			}
		}

		private void DrawChildImage(int index, int childCount, float circleSeed, float goldenAngle)
		{
			if (!(childTexture == null) && !(childRenderTexture == null))
			{
				float num = CalculateCircleRadius(childCount);
				float num2 = (float)Mathf.Max(childTexture.width, childTexture.height) * 0.5f;
				float num3 = (float)childRenderTexture.width * 0.5f;
				float num4 = ((num + num2 > 0f) ? Mathf.Min(1f, num3 / (num + num2)) : 1f);
				float f = circleSeed + (float)index * goldenAngle;
				float num5 = ((childCount <= 1) ? 0f : Mathf.Sqrt((float)index / (float)(childCount - 1)));
				Vector2 vector = Vector2.one * num3 + new Vector2(Mathf.Cos(f), Mathf.Sin(f)) * num * num5 * num4;
				Vector2 vector2 = new Vector2(childTexture.width, childTexture.height) * num4;
				Rect screenRect = new Rect(vector - vector2 * 0.5f, vector2);
				RenderTexture active = RenderTexture.active;
				RenderTexture.active = childRenderTexture;
				GL.PushMatrix();
				GL.LoadPixelMatrix(0f, childRenderTexture.width, 0f, childRenderTexture.height);
				Graphics.DrawTexture(screenRect, childTexture, new Rect(0f, 1f, 1f, -1f), 0, 0, 0, 0, Color.white);
				GL.PopMatrix();
				RenderTexture.active = active;
			}
		}

		private float CalculateCircleRadius(int childCount)
		{
			if (childCount > 1)
			{
				return Mathf.Max(0f, plotRadius) * Mathf.Sqrt(childCount);
			}
			return 0f;
		}

		private void OnDestroy()
		{
			ReleaseRenderTexture();
		}

		private IEnumerator FadeTo(float targetAlpha, float duration)
		{
			if (canvasGroup == null)
			{
				yield break;
			}
			float initialAlpha = canvasGroup.alpha;
			duration = Mathf.Max(0f, duration);
			if (duration <= 0f)
			{
				SetAlpha(targetAlpha);
				yield break;
			}
			float elapsed = 0f;
			while (elapsed < duration)
			{
				elapsed += Time.deltaTime;
				SetAlpha(Mathf.Lerp(initialAlpha, targetAlpha, elapsed / duration));
				yield return null;
			}
			SetAlpha(targetAlpha);
		}

		private void SetAlpha(float alpha)
		{
			if (canvasGroup != null)
			{
				canvasGroup.alpha = Mathf.Clamp01(alpha);
			}
		}
	}
}
