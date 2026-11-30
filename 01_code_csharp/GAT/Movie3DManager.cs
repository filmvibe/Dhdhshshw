using System;
using System.Collections.Generic;
using UnityEngine;

namespace GAT
{
	public class Movie3DManager : MonoBehaviour
	{
		[SerializeField]
		private CanvasGroup canvasGroup;

		private readonly Queue<Movie3D> movieQueue = new Queue<Movie3D>();

		private Movie3D activeMovie;

		private Action queueCompletion;

		private void Awake()
		{
			if (canvasGroup == null)
			{
				canvasGroup = GetComponent<CanvasGroup>();
			}
		}

		public void PlayMovie(Movie3D moviePrefab, Action onComplete = null)
		{
			queueCompletion = onComplete;
			if ((bool)moviePrefab)
			{
				movieQueue.Enqueue(moviePrefab);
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
				Movie3D movie3D = activeMovie;
				movie3D.onEnded = (Action)Delegate.Combine(movie3D.onEnded, new Action(CompleteActiveMovie));
			}
		}

		private void CompleteActiveMovie()
		{
			if (activeMovie != null)
			{
				Movie3D movie3D = activeMovie;
				movie3D.onEnded = (Action)Delegate.Remove(movie3D.onEnded, new Action(CompleteActiveMovie));
				UnityEngine.Object.Destroy(activeMovie.gameObject);
				activeMovie = null;
			}
			movieQueue.Clear();
			Action action = queueCompletion;
			queueCompletion = null;
			action?.Invoke();
		}

		private void StopActiveMovie()
		{
			if (activeMovie != null)
			{
				Movie3D movie3D = activeMovie;
				movie3D.onEnded = (Action)Delegate.Remove(movie3D.onEnded, new Action(CompleteActiveMovie));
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
