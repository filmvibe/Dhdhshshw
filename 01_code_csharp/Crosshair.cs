using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class Crosshair : MonoBehaviour
{
	[Serializable]
	public struct SpriteEntry
	{
		public Sprite sprite;

		public Vector2Int offset;
	}

	[SerializeField]
	private Image crosshairImage;

	[SerializeField]
	private Transform crosshairAnchor;

	[SerializeField]
	private SpriteEntry[] crosshairSprites;

	[SerializeField]
	private TMP_Text crosshairText;

	[SerializeField]
	private TMP_Text rigidTransformPickupCounter;

	[SerializeField]
	private Image interact;

	[SerializeField]
	[Tooltip("Multiplier applied to the sprite's native pixel size")]
	private float sizeMultiplier = 2f;

	public Transform CrosshairAnchor => crosshairAnchor;

	public void SetVisible(bool visible)
	{
		if (base.gameObject.activeSelf != visible)
		{
			base.gameObject.SetActive(visible);
		}
	}

	private void OnValidate()
	{
		EnsureSpriteArraySize();
	}

	private void Awake()
	{
		SetRigidTransformPickupCounter(null, Color.white);
		ShowInteract(show: false);
	}

	public void SetCrosshair(CrosshairStyle style, float rotationDegrees = 0f, Vector2Int? additionalOffset = null)
	{
		EnsureSpriteArraySize();
		if (style >= CrosshairStyle.DEFAULT && (int)style < crosshairSprites.Length)
		{
			SpriteEntry spriteEntry = crosshairSprites[(int)style];
			_InternalSetCrosshair(spriteEntry.sprite, rotationDegrees, spriteEntry.offset + (additionalOffset ?? Vector2Int.zero));
		}
		else
		{
			_InternalSetCrosshair(null, rotationDegrees, additionalOffset ?? Vector2Int.zero);
		}
	}

	public void SetCrosshairText(string text)
	{
		if (crosshairText != null)
		{
			crosshairText.text = text;
		}
	}

	public void SetRigidTransformPickupCounter(int? count, Color color)
	{
		if (!(rigidTransformPickupCounter == null))
		{
			rigidTransformPickupCounter.gameObject.SetActive(count.HasValue);
			rigidTransformPickupCounter.text = count?.ToString() ?? string.Empty;
			rigidTransformPickupCounter.color = color;
		}
	}

	public void ShowInteract(bool show)
	{
		if (interact != null)
		{
			interact.enabled = show;
		}
	}

	private void _InternalSetCrosshair(Sprite sprite, float rotationDegrees, Vector2Int offset)
	{
		if (crosshairImage == null)
		{
			Debug.LogError("Crosshair Image reference is not assigned!", this);
			return;
		}
		crosshairImage.sprite = sprite;
		RectTransform rectTransform = crosshairImage.rectTransform;
		rectTransform.anchoredPosition = new Vector2(offset.x, offset.y);
		rectTransform.localRotation = Quaternion.Euler(0f, 0f, rotationDegrees);
		if (sprite != null)
		{
			Vector2 pivot = new Vector2(sprite.pivot.x / sprite.rect.width, sprite.pivot.y / sprite.rect.height);
			rectTransform.pivot = pivot;
			rectTransform.sizeDelta = new Vector2(sprite.rect.width * sizeMultiplier, sprite.rect.height * sizeMultiplier);
			crosshairImage.preserveAspect = true;
		}
		else
		{
			rectTransform.pivot = new Vector2(0.5f, 0.5f);
			rectTransform.sizeDelta = Vector2.zero;
		}
	}

	private void EnsureSpriteArraySize()
	{
		int length = Enum.GetValues(typeof(CrosshairStyle)).Length;
		if (crosshairSprites == null || crosshairSprites.Length != length)
		{
			Array.Resize(ref crosshairSprites, length);
		}
	}
}
