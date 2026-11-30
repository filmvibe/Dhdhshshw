using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	public sealed class RageMeterAnimation : MonoBehaviour
	{
		private static readonly int DistortionStrengthProperty = Shader.PropertyToID("_DistortionStrength");

		[SerializeField]
		[Min(0f)]
		private float waitBeforeStarting = 1f;

		[SerializeField]
		private Color rageColorOn = Color.red;

		[SerializeField]
		private Color rageColorOff = Color.white;

		[SerializeField]
		[Min(0f)]
		private float rageAnimationDuration = 2f;

		[SerializeField]
		private AudioClip ragePointSound;

		[SerializeField]
		private float ragePointDistortion = 0.02f;

		private Coroutine animationCoroutine;

		private Image[] rageSlots;

		private void OnEnable()
		{
			rageSlots = GetComponentsInChildren<Image>(includeInactive: true);
			animationCoroutine = StartCoroutine(AnimateRageMeter());
		}

		private void OnDisable()
		{
			StopAllCoroutines();
			animationCoroutine = null;
		}

		private IEnumerator AnimateRageMeter()
		{
			float num = Mathf.Max(0f, waitBeforeStarting);
			if (num > 0f)
			{
				yield return new WaitForSeconds(num);
			}
			for (int i = 0; i < rageSlots.Length; i++)
			{
				Image image = rageSlots[i];
				if (!(image == null))
				{
					image.color = rageColorOff;
					SetDistortionStrength(image, 0f);
				}
			}
			int ragePointCount = ((!(WolfMama.ActiveInstance == null)) ? WolfMama.ActiveInstance.RagePoints : 0);
			ragePointCount = Mathf.Clamp(ragePointCount, 0, rageSlots.Length);
			if (rageSlots.Length == 0)
			{
				animationCoroutine = null;
				yield break;
			}
			float slotInterval = Mathf.Max(0f, rageAnimationDuration) / (float)rageSlots.Length;
			for (int slotIndex = 0; slotIndex < rageSlots.Length; slotIndex++)
			{
				if (slotInterval > 0f)
				{
					yield return new WaitForSeconds(slotInterval);
				}
				if (slotIndex >= ragePointCount)
				{
					continue;
				}
				Image image2 = rageSlots[slotIndex];
				if (!(image2 == null))
				{
					image2.color = rageColorOn;
					SetDistortionStrength(image2, ragePointDistortion);
					if (ragePointSound != null)
					{
						World.soundManager?.PlayOneShot(ragePointSound);
					}
					StartCoroutine(AnimateDistortion(image2, slotInterval));
				}
			}
			animationCoroutine = null;
		}

		private IEnumerator AnimateDistortion(Image rageSlot, float duration)
		{
			if (duration <= 0f)
			{
				SetDistortionStrength(rageSlot, 0f);
				yield break;
			}
			float elapsed = 0f;
			while (elapsed < duration)
			{
				elapsed += Time.deltaTime;
				SetDistortionStrength(rageSlot, Mathf.Lerp(ragePointDistortion, 0f, elapsed / duration));
				yield return null;
			}
			SetDistortionStrength(rageSlot, 0f);
		}

		private static void SetDistortionStrength(Image rageSlot, float strength)
		{
			Material material = rageSlot.material;
			if (material != null && material.HasProperty(DistortionStrengthProperty))
			{
				material.SetFloat(DistortionStrengthProperty, strength);
			}
		}
	}
}
