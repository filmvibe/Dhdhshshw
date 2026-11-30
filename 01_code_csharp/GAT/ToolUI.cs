using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace GAT
{
	public class ToolUI : MonoBehaviour
	{
		[Header("References")]
		[SerializeField]
		private RectTransform viewport;

		[SerializeField]
		private RectTransform layoutParent;

		private Image[] toolImages;

		[Header("Tool Sprites")]
		[SerializeField]
		private Sprite[] toolSprites = new Sprite[4];

		[SerializeField]
		private float spriteSize = 48f;

		[Header("Animation")]
		[SerializeField]
		[Range(0f, 1f)]
		private float inactiveAlpha = 0.5f;

		[SerializeField]
		[Min(1f)]
		private float activeToolResize = 1.2f;

		[SerializeField]
		[Min(0f)]
		private float toolChangeDuration = 0.35f;

		private LayoutElement[] _layoutElements;

		private Coroutine _selectionAnimation;

		private bool _layoutInitialized;

		private void Awake()
		{
			InitializeLayout();
			ConfigureSprites();
		}

		private void OnEnable()
		{
			InitializeLayout();
			ConfigureSprites();
			if (World.playerController != null)
			{
				World.playerController.onToolSelected += OnToolSelected;
				OnToolSelected(null, World.playerController.CurrentTool);
			}
			else
			{
				OnToolSelected(null, null);
			}
		}

		private void OnDisable()
		{
			if (World.playerController != null)
			{
				World.playerController.onToolSelected -= OnToolSelected;
			}
			if (_selectionAnimation != null)
			{
				StopCoroutine(_selectionAnimation);
				_selectionAnimation = null;
			}
		}

		private void OnDestroy()
		{
			if (toolImages == null)
			{
				return;
			}
			for (int i = 0; i < toolImages.Length; i++)
			{
				if (toolImages[i] != null)
				{
					UnityEngine.Object.Destroy(toolImages[i].gameObject);
				}
			}
		}

		private void InitializeLayout()
		{
			if (!_layoutInitialized)
			{
				int length = Enum.GetValues(typeof(Tool.ToolEnum)).Length;
				toolImages = new Image[length];
				_layoutElements = new LayoutElement[length];
				for (int i = 1; i < length; i++)
				{
					Tool.ToolEnum toolEnum = (Tool.ToolEnum)i;
					GameObject obj = new GameObject($"ToolImage_{toolEnum}", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
					obj.transform.SetParent(layoutParent, worldPositionStays: false);
					Image component = obj.GetComponent<Image>();
					LayoutElement component2 = obj.GetComponent<LayoutElement>();
					toolImages[i] = component;
					_layoutElements[i] = component2;
					component2.preferredWidth = spriteSize;
					component2.preferredHeight = spriteSize;
				}
				if (layoutParent != null)
				{
					LayoutRebuilder.ForceRebuildLayoutImmediate(layoutParent);
				}
				_layoutInitialized = true;
			}
		}

		private void ConfigureSprites()
		{
			if (toolImages == null)
			{
				return;
			}
			for (int i = 0; i < toolImages.Length; i++)
			{
				if (i != 0)
				{
					Image image = toolImages[i];
					if (!(image == null))
					{
						Sprite sprite = ((toolSprites != null && i < toolSprites.Length) ? toolSprites[i] : null);
						image.sprite = sprite;
					}
				}
			}
		}

		private void OnToolSelected(Tool oldTool, Tool newTool)
		{
			if (!_layoutInitialized)
			{
				InitializeLayout();
			}
			int toolIndex = GetToolIndex(newTool);
			SetImageAlpha(toolIndex);
			if (_selectionAnimation != null)
			{
				StopCoroutine(_selectionAnimation);
			}
			_selectionAnimation = StartCoroutine(AnimateSelection(toolIndex));
		}

		private int GetToolIndex(Tool tool)
		{
			if (tool == null || toolImages == null)
			{
				return -1;
			}
			int toolEnum = (int)tool.toolEnum;
			if (toolEnum < 0 || toolEnum >= toolImages.Length)
			{
				return -1;
			}
			return toolEnum;
		}

		private void SetImageAlpha(int selectedIndex)
		{
			if (toolImages == null)
			{
				return;
			}
			for (int i = 0; i < toolImages.Length; i++)
			{
				Image image = toolImages[i];
				if (!(image == null))
				{
					Color color = image.color;
					color.a = ((i == selectedIndex) ? 1f : inactiveAlpha);
					image.color = color;
				}
			}
		}

		private IEnumerator AnimateSelection(int selectedIndex)
		{
			if (_layoutElements == null)
			{
				yield break;
			}
			Vector2 startPosition = ((layoutParent != null) ? layoutParent.anchoredPosition : Vector2.zero);
			Vector2[] startSizes = new Vector2[_layoutElements.Length];
			Vector2[] targetSizes = new Vector2[_layoutElements.Length];
			for (int i = 0; i < _layoutElements.Length; i++)
			{
				LayoutElement layoutElement = _layoutElements[i];
				if (!(layoutElement == null))
				{
					startSizes[i] = new Vector2(layoutElement.preferredWidth, layoutElement.preferredHeight);
					float num = ((i == selectedIndex) ? Mathf.Max(0f, activeToolResize) : 1f);
					targetSizes[i] = Vector2.one * spriteSize * num;
				}
			}
			ApplyPreferredSizes(targetSizes);
			ForceLayoutRebuild();
			Vector2 targetPosition = ((selectedIndex >= 0) ? GetCenteredLayoutPosition(selectedIndex) : startPosition);
			ApplyPreferredSizes(startSizes);
			if (layoutParent != null)
			{
				layoutParent.anchoredPosition = startPosition;
			}
			ForceLayoutRebuild();
			float duration = Mathf.Max(0f, toolChangeDuration);
			if (duration <= 0f)
			{
				ApplyPreferredSizes(targetSizes);
				if (layoutParent != null)
				{
					layoutParent.anchoredPosition = targetPosition;
				}
				ForceLayoutRebuild();
				_selectionAnimation = null;
				yield break;
			}
			float elapsed = 0f;
			while (elapsed < duration)
			{
				elapsed += Time.unscaledDeltaTime;
				float num2 = Mathf.Clamp01(elapsed / duration);
				float t = EaseOutCubic(num2);
				for (int j = 0; j < _layoutElements.Length; j++)
				{
					LayoutElement layoutElement2 = _layoutElements[j];
					if (!(layoutElement2 == null))
					{
						Vector2 vector = Vector2.Lerp(startSizes[j], targetSizes[j], t);
						layoutElement2.preferredWidth = vector.x;
						layoutElement2.preferredHeight = vector.y;
					}
				}
				if (layoutParent != null)
				{
					layoutParent.anchoredPosition = Vector2.Lerp(startPosition, targetPosition, num2);
				}
				ForceLayoutRebuild();
				yield return null;
			}
			ApplyPreferredSizes(targetSizes);
			if (layoutParent != null)
			{
				layoutParent.anchoredPosition = targetPosition;
			}
			ForceLayoutRebuild();
			_selectionAnimation = null;
		}

		private void ApplyPreferredSizes(Vector2[] sizes)
		{
			for (int i = 0; i < _layoutElements.Length; i++)
			{
				LayoutElement layoutElement = _layoutElements[i];
				if (!(layoutElement == null))
				{
					layoutElement.preferredWidth = sizes[i].x;
					layoutElement.preferredHeight = sizes[i].y;
				}
			}
		}

		private void ForceLayoutRebuild()
		{
			if (!(layoutParent == null))
			{
				Canvas.ForceUpdateCanvases();
				LayoutRebuilder.ForceRebuildLayoutImmediate(layoutParent);
			}
		}

		private Vector2 GetCenteredLayoutPosition(int selectedIndex)
		{
			if (layoutParent == null || viewport == null || toolImages == null || selectedIndex < 0 || selectedIndex >= toolImages.Length)
			{
				if (!(layoutParent != null))
				{
					return Vector2.zero;
				}
				return layoutParent.anchoredPosition;
			}
			Image image = toolImages[selectedIndex];
			if (image == null)
			{
				return layoutParent.anchoredPosition;
			}
			Vector3 vector = layoutParent.InverseTransformPoint(image.rectTransform.TransformPoint(image.rectTransform.rect.center));
			Vector3 vector2 = layoutParent.InverseTransformPoint(viewport.TransformPoint(viewport.rect.center)) - vector;
			return layoutParent.anchoredPosition + new Vector2(vector2.x, vector2.y);
		}

		private static float EaseOutCubic(float value)
		{
			float num = 1f - value;
			return 1f - num * num * num;
		}
	}
}
