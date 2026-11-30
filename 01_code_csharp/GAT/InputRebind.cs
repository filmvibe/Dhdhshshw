using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace GAT
{
	public sealed class InputRebind : MonoBehaviour
	{
		[SerializeField]
		private TMP_Text label;

		[SerializeField]
		private TMP_Text currentBinding;

		[SerializeField]
		private Button button;

		private InputMenu _inputMenu;

		private InputAction _action;

		private int _bindingIndex;

		internal InputAction Action => _action;

		internal int BindingIndex => _bindingIndex;

		public void Initialize(InputMenu inputMenu, string bindingLabel, InputAction action, int bindingIndex)
		{
			_inputMenu = inputMenu;
			_action = action;
			_bindingIndex = bindingIndex;
			if (label != null)
			{
				label.text = bindingLabel;
			}
			if (button != null)
			{
				button.onClick.RemoveListener(BeginRebind);
				button.onClick.AddListener(BeginRebind);
			}
			RefreshBinding();
		}

		public void RefreshBinding()
		{
			if (!(currentBinding == null) && _action != null)
			{
				currentBinding.text = _action.GetBindingDisplayString(_bindingIndex, InputBinding.DisplayStringOptions.DontIncludeInteractions);
			}
		}

		public void BeginRebind()
		{
			_inputMenu?.BeginRebind(this);
		}
	}
}
