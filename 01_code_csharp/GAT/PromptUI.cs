using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace GAT
{
	public class PromptUI : MonoBehaviour
	{
		private class PromptRequest
		{
			public bool alert;

			public string message;

			public Action<bool> onConsent;

			public bool okOnly;

			public bool textOnly;
		}

		[SerializeField]
		private TMP_Text messageText;

		[SerializeField]
		private GameObject promptContainer;

		[SerializeField]
		private GameObject yesNoContainer;

		[SerializeField]
		private GameObject okContainer;

		[SerializeField]
		private AudioClip acceptAudioClip;

		[SerializeField]
		private AudioClip cancelAudioClip;

		[SerializeField]
		private AudioClip alertAudioClip;

		private readonly Queue<PromptRequest> promptQueue = new Queue<PromptRequest>();

		private PromptRequest currentPrompt;

		public bool IsShowing => currentPrompt != null;

		private void Awake()
		{
			SetVisible(visible: false);
		}

		private void OnEnable()
		{
			if (currentPrompt != null)
			{
				SetButtonMode(currentPrompt.okOnly);
				SetVisible(visible: true);
			}
		}

		private void OnDisable()
		{
			PlayerController.showCursor.Remove(PlayerController.ReasonToShowCursor.PROMPT_UI);
		}

		public void Prompt(bool alert, string message, Action<bool> onConsent)
		{
			promptQueue.Enqueue(new PromptRequest
			{
				alert = alert,
				message = message,
				onConsent = onConsent
			});
			ShowNextPrompt();
		}

		public void Consent(bool consent)
		{
			if (currentPrompt == null)
			{
				return;
			}
			PromptRequest promptRequest = currentPrompt;
			currentPrompt = null;
			SetVisible(visible: false);
			PlayDecisionSound(consent);
			try
			{
				promptRequest.onConsent?.Invoke(consent);
			}
			finally
			{
				ShowNextPrompt();
			}
		}

		public void ShowMessage(string message)
		{
			promptQueue.Enqueue(new PromptRequest
			{
				alert = true,
				message = message,
				okOnly = true
			});
			ShowNextPrompt();
		}

		public void ShowTextOnly(string message)
		{
			promptQueue.Enqueue(new PromptRequest
			{
				message = message,
				textOnly = true
			});
			ShowNextPrompt();
		}

		public void DismissTextOnly()
		{
			if (currentPrompt != null && currentPrompt.textOnly)
			{
				currentPrompt = null;
				SetVisible(visible: false);
				ShowNextPrompt();
			}
		}

		public void SetCurrentMessage(string message)
		{
			if (currentPrompt != null)
			{
				currentPrompt.message = message;
				if (messageText != null)
				{
					messageText.text = message;
				}
			}
		}

		private void ShowNextPrompt()
		{
			if (currentPrompt == null && promptQueue.Count != 0)
			{
				currentPrompt = promptQueue.Dequeue();
				if (messageText != null)
				{
					messageText.text = currentPrompt.message;
				}
				SetButtonMode(currentPrompt.okOnly);
				SetVisible(visible: true);
				if (currentPrompt.alert && alertAudioClip != null)
				{
					World.soundManager?.PlayOneShot(alertAudioClip, 0.7f);
				}
			}
		}

		private void PlayDecisionSound(bool consent)
		{
			AudioClip audioClip = (consent ? acceptAudioClip : cancelAudioClip);
			if (audioClip != null)
			{
				World.soundManager?.PlayOneShot(audioClip);
			}
		}

		private void SetButtonMode(bool okOnly)
		{
			if (currentPrompt != null && currentPrompt.textOnly)
			{
				if (yesNoContainer != null)
				{
					yesNoContainer.SetActive(value: false);
				}
				if (okContainer != null)
				{
					okContainer.SetActive(value: false);
				}
			}
			else
			{
				if (yesNoContainer != null)
				{
					yesNoContainer.SetActive(!okOnly);
				}
				if (okContainer != null)
				{
					okContainer.SetActive(okOnly);
				}
			}
		}

		private void SetVisible(bool visible)
		{
			if (visible)
			{
				PlayerController.showCursor.Add(PlayerController.ReasonToShowCursor.PROMPT_UI);
			}
			else
			{
				PlayerController.showCursor.Remove(PlayerController.ReasonToShowCursor.PROMPT_UI);
			}
			if (!(promptContainer == null))
			{
				promptContainer.SetActive(visible);
			}
		}
	}
}
