using UnityEngine;

namespace VRRecorder {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private Animator animator;
        [SerializeField] private float speed = 1;
        [SerializeField][Range(0, 1)] private float normalizedStartTime;
        private bool firstStart = true;


        private void Start() {
            if(!animator) return;
            animator.speed = speed;
            animator.enabled = false;
        }

        private void Update() {
            if(Input.GetKeyDown(KeyCode.Space)) {
                animator.enabled = !animator.enabled;
            }
        }

        public void TogglePlayState() {
            animator.enabled = !animator.enabled;
            if(firstStart) {
                firstStart = false;
                animator.Play(0, -1, normalizedStartTime);
            }
        }
    }
}