using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	[RequireComponent(typeof(Image))]
	public sealed class BlinkingImage : MonoBehaviour
	{
		[SerializeField]
		private float blinkingInterval = 0.5f;

		private Image image;

		private float timer;

		private bool isVisible = true;

		private void Awake()
		{
			image = GetComponent<Image>();
			SetAlpha(1f);
		}

		private void Update()
		{
			timer += Time.deltaTime;
			if (!(timer < Mathf.Max(0f, blinkingInterval)))
			{
				timer = 0f;
				isVisible = !isVisible;
				SetAlpha(isVisible ? 1f : 0f);
			}
		}

		private void OnDisable()
		{
			timer = 0f;
			isVisible = true;
			SetAlpha(1f);
		}

		private void SetAlpha(float alpha)
		{
			if (!(image == null))
			{
				Color color = image.color;
				color.a = alpha;
				image.color = color;
			}
		}
	}
}
