using TMPro;
using UnityEngine;

[RequireComponent(typeof(TMP_InputField))]
public class TMP_InputField_AutoResize : MonoBehaviour
{
	private TMP_InputField inputField;

	private RectTransform rectTransform;

	[Header("Size Constraints")]
	public float minWidth = 100f;

	public float maxWidth = 1000f;

	public float padding = 20f;

	private void Awake()
	{
		inputField = GetComponent<TMP_InputField>();
		rectTransform = GetComponent<RectTransform>();
	}

	private void OnEnable()
	{
		inputField.onValueChanged.AddListener(ResizeToText);
	}

	private void OnDisable()
	{
		inputField.onValueChanged.RemoveListener(ResizeToText);
	}

	private void Start()
	{
		ResizeToText(inputField.text);
	}

	private void ResizeToText(string text)
	{
		if (!(inputField.textComponent == null))
		{
			float x = Mathf.Clamp(inputField.textComponent.preferredWidth + padding, minWidth, maxWidth);
			rectTransform.sizeDelta = new Vector2(x, rectTransform.sizeDelta.y);
		}
	}
}
