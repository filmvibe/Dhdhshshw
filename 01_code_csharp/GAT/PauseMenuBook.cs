using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace GAT
{
	public sealed class PauseMenuBook : MonoBehaviour
	{
		private const string OffscreenUiLayerName = "offscreen_ui";

		private const string OverlayTextureProperty = "_OverlayTex";

		private const float MinFov = 60f;

		private const float MaxFov = 120f;

		private const float MinLocalZ = 0.085f;

		private const float MaxLocalZ = 0.25f;

		private static PauseMenuBook _activeInstance;

		[SerializeField]
		private int bookResolution = 1024;

		[SerializeField]
		private RectTransform bookCanvas;

		[SerializeField]
		private Renderer bookRenderer;

		[SerializeField]
		private Animator bookAnimator;

		[SerializeField]
		private string openAnimation = "open";

		[SerializeField]
		private string closeAnimation = "close";

		[SerializeField]
		private GameObject mainMenu;

		[SerializeField]
		private GameObject graphics;

		[SerializeField]
		private GameObject controls;

		[SerializeField]
		private GameObject[] tutorials;

		[SerializeField]
		private AudioClip pageFlip;

		[SerializeField]
		[Min(0f)]
		private float closeCrossFadeDuration = 0.08f;

		[SerializeField]
		[Min(0.01f)]
		private float cameraDistance = 1f;

		[SerializeField]
		[Min(0f)]
		private int cleanRendererIndex = 1;

		[Header("Canvas Tuning")]
		[SerializeField]
		[Range(-2f, 2f)]
		private float canvasScalePercent;

		[SerializeField]
		[Range(-0.25f, 0.25f)]
		private float canvasLocalPositionYOffset;

		private Canvas _canvas;

		private Camera _uiCamera;

		private RenderTexture _renderTexture;

		private bool _cursorClaimed;

		private bool _crosshairHidden;

		private bool _isClosing;

		private GameObject _currentPage;

		private GameObject _previousPage;

		private int _tutorialPageIndex = -1;

		private GraphicsMenu _graphicsMenu;

		private Vector3 _canvasBaseScale;

		private Vector3 _canvasBaseLocalPosition;

		private readonly Vector3[] _canvasCorners = new Vector3[4];

		public static PauseMenuBook ActiveInstance => _activeInstance;

		public bool IsClosing => _isClosing;

		public SkinnedMeshRenderer BookSkinnedMeshRenderer => bookRenderer as SkinnedMeshRenderer;

		private void Awake()
		{
			ResolveReferences();
			InitializePages();
			if (bookCanvas != null)
			{
				_canvasBaseScale = bookCanvas.localScale;
				_canvasBaseLocalPosition = bookCanvas.localPosition;
			}
			CreateRenderTexture();
			CreateUiCamera();
			BindRenderTextureToBookMaterial();
			if (bookAnimator != null)
			{
				bookAnimator.updateMode = AnimatorUpdateMode.UnscaledTime;
			}
		}

		private void OnEnable()
		{
			_activeInstance = this;
			Camera main = Camera.main;
			ApplyFov((main != null) ? main.fieldOfView : 90f);
			ClaimCursor();
			HideCrosshair();
		}

		private void OnDisable()
		{
			if (_activeInstance == this)
			{
				_activeInstance = null;
			}
		}

		private void LateUpdate()
		{
			if (!(_uiCamera == null) && !(bookCanvas == null))
			{
				Camera main = Camera.main;
				if (_canvas != null)
				{
					_canvas.worldCamera = ((main != null) ? main : _uiCamera);
				}
				Canvas.ForceUpdateCanvases();
				ApplyCanvasTuning();
				AlignUiCameraToCanvas();
			}
		}

		public void Open()
		{
			_isClosing = false;
			ClaimCursor();
			HideCrosshair();
			if (!(bookAnimator == null) && !string.IsNullOrEmpty(openAnimation))
			{
				bookAnimator.Play(openAnimation, 0, 0f);
				bookAnimator.Update(0f);
			}
		}

		public void Close()
		{
			if (!_isClosing)
			{
				_isClosing = true;
				ReleaseCursor();
				ShowCrosshair();
				if (bookAnimator == null || string.IsNullOrEmpty(closeAnimation))
				{
					Object.Destroy(base.gameObject);
				}
				else
				{
					bookAnimator.CrossFadeInFixedTime(closeAnimation, Mathf.Max(0f, closeCrossFadeDuration), 0, 0f);
				}
			}
		}

		public void HandleClosedAnimationEvent()
		{
			if (_isClosing)
			{
				Object.Destroy(base.gameObject);
			}
		}

		public void ApplyFov(float value)
		{
			float t = Mathf.InverseLerp(60f, 120f, value);
			Vector3 localPosition = base.transform.localPosition;
			localPosition.z = Mathf.Lerp(0.25f, 0.085f, t);
			base.transform.localPosition = localPosition;
		}

		private void ResolveReferences()
		{
			if (bookCanvas == null)
			{
				Canvas componentInChildren = GetComponentInChildren<Canvas>(includeInactive: true);
				bookCanvas = ((componentInChildren != null) ? (componentInChildren.transform as RectTransform) : null);
			}
			_canvas = ((bookCanvas != null) ? bookCanvas.GetComponent<Canvas>() : null);
			if (bookRenderer == null)
			{
				bookRenderer = GetComponentInChildren<Renderer>(includeInactive: true);
			}
			if (bookAnimator == null)
			{
				bookAnimator = GetComponentInChildren<Animator>(includeInactive: true);
			}
		}

		private void InitializePages()
		{
			_currentPage = ((mainMenu != null) ? mainMenu : ((graphics != null) ? graphics : controls));
			_graphicsMenu = ((graphics != null) ? graphics.GetComponentInChildren<GraphicsMenu>(includeInactive: true) : null);
			if (mainMenu != null)
			{
				mainMenu.SetActive(_currentPage == mainMenu);
			}
			if (graphics != null)
			{
				graphics.SetActive(_currentPage == graphics);
			}
			if (controls != null)
			{
				controls.SetActive(_currentPage == controls);
			}
			if (tutorials == null)
			{
				return;
			}
			for (int i = 0; i < tutorials.Length; i++)
			{
				if (tutorials[i] != null)
				{
					tutorials[i].SetActive(value: false);
				}
			}
		}

		private void ShowPage(GameObject page)
		{
			if (page == null)
			{
				return;
			}
			int tutorialPageIndex = GetTutorialPageIndex(page);
			if (page == _currentPage)
			{
				_tutorialPageIndex = tutorialPageIndex;
				return;
			}
			GameObject currentPage = _currentPage;
			if (currentPage != null)
			{
				currentPage.SetActive(value: false);
			}
			page.SetActive(value: true);
			_previousPage = currentPage;
			_currentPage = page;
			_tutorialPageIndex = tutorialPageIndex;
			if (pageFlip != null)
			{
				World.soundManager?.PlayOneShot(pageFlip, 0.5f);
			}
		}

		private int GetTutorialPageIndex(GameObject page)
		{
			if (tutorials == null)
			{
				return -1;
			}
			for (int i = 0; i < tutorials.Length; i++)
			{
				if (tutorials[i] == page)
				{
					return i;
				}
			}
			return -1;
		}

		private void ReturnToPreviousPage()
		{
			GameObject page = ((_previousPage != null) ? _previousPage : mainMenu);
			ShowPage(page);
			_previousPage = null;
		}

		private void ApplyCanvasTuning()
		{
			if (!(bookCanvas == null))
			{
				float y = _canvasBaseScale.x * (1f + canvasScalePercent * 0.01f);
				bookCanvas.localScale = new Vector3(_canvasBaseScale.x, y, _canvasBaseScale.z);
				Vector3 canvasBaseLocalPosition = _canvasBaseLocalPosition;
				canvasBaseLocalPosition.y += canvasLocalPositionYOffset;
				bookCanvas.localPosition = canvasBaseLocalPosition;
			}
		}

		private void CreateRenderTexture()
		{
			Canvas.ForceUpdateCanvases();
			float num = (GetCanvasWorldSize(out var width, out var height) ? (width / Mathf.Max(0.0001f, height)) : 1f);
			int num2 = Mathf.Max(1, bookResolution);
			int width2 = ((num >= 1f) ? num2 : Mathf.Max(1, Mathf.RoundToInt((float)num2 * num)));
			int height2 = ((num >= 1f) ? Mathf.Max(1, Mathf.RoundToInt((float)num2 / num)) : num2);
			RenderTextureDescriptor renderTextureDescriptor = new RenderTextureDescriptor(width2, height2, RenderTextureFormat.ARGB32, 24);
			renderTextureDescriptor.sRGB = true;
			renderTextureDescriptor.useMipMap = false;
			renderTextureDescriptor.autoGenerateMips = false;
			RenderTextureDescriptor desc = renderTextureDescriptor;
			_renderTexture = new RenderTexture(desc)
			{
				name = base.name + " UI",
				filterMode = FilterMode.Bilinear,
				wrapMode = TextureWrapMode.Clamp
			};
			_renderTexture.Create();
		}

		private void CreateUiCamera()
		{
			if (bookCanvas == null || _renderTexture == null)
			{
				return;
			}
			int num = LayerMask.NameToLayer("offscreen_ui");
			if (num < 0)
			{
				Debug.LogError("[PauseMenuBook] Layer 'offscreen_ui' does not exist.", this);
				return;
			}
			SetLayerRecursively(bookCanvas.gameObject, num);
			if (_canvas != null)
			{
				_canvas.renderMode = RenderMode.WorldSpace;
			}
			GameObject gameObject = new GameObject("Pause Menu UI Camera");
			gameObject.transform.SetParent(base.transform, worldPositionStays: false);
			_uiCamera = gameObject.AddComponent<Camera>();
			_uiCamera.orthographic = true;
			_uiCamera.clearFlags = CameraClearFlags.Color;
			_uiCamera.backgroundColor = Color.clear;
			_uiCamera.cullingMask = 1 << num;
			_uiCamera.allowHDR = false;
			_uiCamera.allowMSAA = false;
			_uiCamera.useOcclusionCulling = false;
			_uiCamera.nearClipPlane = 0.01f;
			_uiCamera.farClipPlane = 100f;
			_uiCamera.targetTexture = _renderTexture;
			UniversalAdditionalCameraData universalAdditionalCameraData = _uiCamera.GetUniversalAdditionalCameraData();
			universalAdditionalCameraData.SetRenderer(cleanRendererIndex);
			universalAdditionalCameraData.renderPostProcessing = false;
			universalAdditionalCameraData.volumeLayerMask = 0;
			universalAdditionalCameraData.volumeTrigger = null;
		}

		private void AlignUiCameraToCanvas()
		{
			if (GetCanvasWorldSize(out var width, out var height))
			{
				Vector3 vector = _canvasCorners[0];
				Vector3 vector2 = _canvasCorners[1];
				Vector3 vector3 = _canvasCorners[2];
				Vector3 normalized = (vector3 - vector2).normalized;
				Vector3 normalized2 = (vector2 - vector).normalized;
				Vector3 normalized3 = Vector3.Cross(normalized, normalized2).normalized;
				Vector3 vector4 = (vector + vector3) * 0.5f;
				float num = Mathf.Max(0.01f, cameraDistance);
				_uiCamera.transform.SetPositionAndRotation(vector4 + normalized3 * num, Quaternion.LookRotation(-normalized3, normalized2));
				float num2 = ((_uiCamera.targetTexture != null) ? ((float)_uiCamera.targetTexture.width / (float)_uiCamera.targetTexture.height) : (width / height));
				_uiCamera.aspect = num2;
				_uiCamera.orthographicSize = 0.5f * Mathf.Max(height, width / num2);
				_uiCamera.nearClipPlane = Mathf.Max(0.001f, num * 0.5f);
				_uiCamera.farClipPlane = Mathf.Max(10f, num + 10f);
			}
		}

		private bool GetCanvasWorldSize(out float width, out float height)
		{
			width = 0f;
			height = 0f;
			if (bookCanvas == null)
			{
				return false;
			}
			bookCanvas.GetWorldCorners(_canvasCorners);
			width = Vector3.Distance(_canvasCorners[0], _canvasCorners[3]);
			height = Vector3.Distance(_canvasCorners[0], _canvasCorners[1]);
			if (width > 0.0001f)
			{
				return height > 0.0001f;
			}
			return false;
		}

		private void BindRenderTextureToBookMaterial()
		{
			if (!(bookRenderer == null))
			{
				Material sharedMaterial = bookRenderer.sharedMaterial;
				if (sharedMaterial == null)
				{
					Debug.LogError("[PauseMenuBook] Book renderer has no first material.", bookRenderer);
				}
				else if (!sharedMaterial.HasProperty("_OverlayTex"))
				{
					Debug.LogError("[PauseMenuBook] Book material does not expose an _OverlayTex property.", bookRenderer);
				}
				else
				{
					sharedMaterial.SetTexture("_OverlayTex", _renderTexture);
				}
			}
		}

		private static void SetLayerRecursively(GameObject target, int layer)
		{
			target.layer = layer;
			for (int i = 0; i < target.transform.childCount; i++)
			{
				SetLayerRecursively(target.transform.GetChild(i).gameObject, layer);
			}
		}

		private void OnDestroy()
		{
			ReleaseCursor();
			ShowCrosshair();
			if (_renderTexture != null)
			{
				_renderTexture.Release();
				Object.Destroy(_renderTexture);
			}
		}

		private void ClaimCursor()
		{
			if (!_cursorClaimed)
			{
				PlayerController.showCursor.Add(PlayerController.ReasonToShowCursor.PAUSE_MENU);
				_cursorClaimed = true;
			}
		}

		private void ReleaseCursor()
		{
			if (_cursorClaimed)
			{
				PlayerController.showCursor.Remove(PlayerController.ReasonToShowCursor.PAUSE_MENU);
				_cursorClaimed = false;
			}
		}

		private void HideCrosshair()
		{
			Crosshair crosshair = World.crosshair;
			if (!(crosshair == null) && crosshair.gameObject.activeSelf && !_crosshairHidden)
			{
				crosshair.SetVisible(visible: false);
				_crosshairHidden = true;
			}
		}

		private void ShowCrosshair()
		{
			if (_crosshairHidden)
			{
				Crosshair crosshair = World.crosshair;
				if (crosshair != null)
				{
					crosshair.SetVisible(visible: true);
				}
				_crosshairHidden = false;
			}
		}

		public void Tutorials()
		{
			if (tutorials != null && tutorials.Length != 0)
			{
				ShowPage(tutorials[0]);
			}
		}

		public void NextPage()
		{
			if (tutorials != null && _tutorialPageIndex >= 0 && _tutorialPageIndex < tutorials.Length - 1)
			{
				ShowPage(tutorials[_tutorialPageIndex + 1]);
			}
		}

		public void PrevPage()
		{
			if (_tutorialPageIndex <= 0)
			{
				ShowPage(mainMenu);
			}
			else
			{
				ShowPage(tutorials[_tutorialPageIndex - 1]);
			}
		}

		public void Graphics()
		{
			ShowPage(graphics);
		}

		public void Controls()
		{
			ShowPage(controls);
		}

		public void Back()
		{
			if (_currentPage == graphics && _graphicsMenu != null && _graphicsMenu.HasUnconfirmedChanges)
			{
				_graphicsMenu.PromptToSave(ReturnToPreviousPage);
			}
			else
			{
				ReturnToPreviousPage();
			}
		}

		public void Wishlist()
		{
			Application.OpenURL("https://store.steampowered.com/app/5072600/Family_Time/");
		}

		public void QuitGame()
		{
			Application.Quit();
		}

		public void Patreon()
		{
			Application.OpenURL("https://www.patreon.com/sgthale");
		}
	}
}
