using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	[RequireComponent(typeof(CanvasGroup))]
	public class Movie2DManager : MonoBehaviour
	{
		[SerializeField]
		private CanvasGroup canvasGroup;

		[SerializeField]
		[Min(0f)]
		private float fadeDuration = 0.5f;

		private readonly Queue<GameObject> movieQueue = new Queue<GameObject>();

		private GameObject activeMovie;

		private Coroutine playbackCoroutine;

		private Action queueCompletion;

		private void Awake()
		{
			if (canvasGroup == null)
			{
				canvasGroup = GetComponent<CanvasGroup>();
			}
		}

		public void PlayMovie(GameObject moviePrefab, Action onComplete = null)
		{
			PlayMovies((moviePrefab == null) ? null : new GameObject[1] { moviePrefab }, onComplete);
		}

		public void PlayMovies(IReadOnlyList<GameObject> moviePrefabs, Action onComplete = null)
		{
			StopActiveMovie();
			queueCompletion = onComplete;
			if (moviePrefabs != null)
			{
				for (int i = 0; i < moviePrefabs.Count; i++)
				{
					GameObject gameObject = moviePrefabs[i];
					if (gameObject != null)
					{
						movieQueue.Enqueue(gameObject);
					}
				}
			}
			PlayNextMovie();
		}

		private void PlayNextMovie()
		{
			if (movieQueue.Count == 0)
			{
				Action action = queueCompletion;
				queueCompletion = null;
				action?.Invoke();
			}
			else
			{
				activeMovie = UnityEngine.Object.Instantiate(movieQueue.Dequeue(), base.transform, worldPositionStays: false);
				Movie2DFrame[] componentsInChildren = activeMovie.GetComponentsInChildren<Movie2DFrame>(includeInactive: true);
				SetFramesActive(componentsInChildren, isActive: false);
				activeMovie.gameObject.SetActive(value: true);
				playbackCoroutine = StartCoroutine(PlayMovieRoutine(activeMovie, componentsInChildren));
			}
		}

		private IEnumerator PlayMovieRoutine(GameObject movie, Movie2DFrame[] frames)
		{
			if (canvasGroup != null)
			{
				canvasGroup.alpha = 0f;
			}
			foreach (Movie2DFrame frame in frames)
			{
				if (!(frame == null))
				{
					frame.gameObject.SetActive(value: true);
					yield return FadeTo(canvasGroup, 1f);
					if (frame.Sound != null)
					{
						World.soundManager?.PlayOneShot(frame.Sound, frame.Volume);
					}
					float num = Mathf.Max(0f, frame.Duration);
					if (num > 0f)
					{
						yield return new WaitForSeconds(num);
					}
					yield return FadeTo(canvasGroup, 0f);
					frame.gameObject.SetActive(value: false);
				}
			}
			if (activeMovie == movie)
			{
				activeMovie = null;
				playbackCoroutine = null;
			}
			UnityEngine.Object.Destroy(movie.gameObject);
			PlayNextMovie();
		}

		private static void SetFramesActive(Movie2DFrame[] frames, bool isActive)
		{
			for (int i = 0; i < frames.Length; i++)
			{
				if (frames[i] != null)
				{
					frames[i].gameObject.SetActive(isActive);
				}
			}
		}

		private IEnumerator FadeTo(CanvasGroup canvasGroup, float targetAlpha)
		{
			if (canvasGroup == null)
			{
				yield break;
			}
			float initialAlpha = canvasGroup.alpha;
			float duration = Mathf.Max(0f, fadeDuration);
			if (duration <= 0f)
			{
				canvasGroup.alpha = targetAlpha;
				yield break;
			}
			float elapsed = 0f;
			while (elapsed < duration)
			{
				elapsed += Time.deltaTime;
				canvasGroup.alpha = Mathf.Lerp(initialAlpha, targetAlpha, elapsed / duration);
				yield return null;
			}
			canvasGroup.alpha = targetAlpha;
		}

		private void StopActiveMovie()
		{
			if (playbackCoroutine != null)
			{
				StopCoroutine(playbackCoroutine);
				playbackCoroutine = null;
			}
			if (activeMovie != null)
			{
				UnityEngine.Object.Destroy(activeMovie.gameObject);
				activeMovie = null;
			}
			movieQueue.Clear();
			queueCompletion = null;
		}

		private void OnDisable()
		{
			StopActiveMovie();
		}
	}
}
