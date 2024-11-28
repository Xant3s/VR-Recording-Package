using UnityEngine;

namespace VRRecorder {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private float speed = 1;
        [SerializeField][Range(0, 1)] private float normalizedStartTime;
        private Animator animator;


        private void Awake() {
            animator = GetComponent<Animator>();
        }

        private void Start() {
            animator.speed = speed;
            animator.Play(0, -1, normalizedStartTime);
        }

        private void Update() {
            if(Input.GetKeyDown(KeyCode.Space)) {
                animator.enabled = !animator.enabled;
            }
        }
    }
}