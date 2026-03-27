using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

public class VRCanvas : MonoBehaviour {
    [SerializeField] private Button followButton;
    [SerializeField] private CarryCanvas carryCanvas;
    [SerializeField] private ToggleAlwaysOnTop toggleAlwaysOnTop;
    [SerializeField] private bool followMode;
    [SerializeField] public float distance = 1.0f;
    [SerializeField] public float speed = 10f;

    [Tooltip("Minimum distance camera must move before HUD updates position.")] 
    [SerializeField] private float minPositionDelta = 0.01f;

    [Tooltip("Minimum angle camera must rotate before HUD updates rotation.")] 
    [SerializeField] private float minRotationDelta = 1.0f;

    private Transform cameraTransform;
    private bool branchingRecordingActive;


    private void Awake() {
        followButton?.onClick.AddListener(() => {
            followMode = !followMode;
            if(followMode)
                SnapInFrontOfCamera();
            ApplyFollowMode();
        });
    }

    private void Start() {
        var mainCamera = Camera.main;
        if(mainCamera != null) cameraTransform = mainCamera.transform;

        if(followMode)
            SnapInFrontOfCamera();

        ApplyFollowMode();

        if(GlobalStateMachine.Instance) {
            GlobalStateMachine.Instance.onStartBranchingRecording.AddListener(OnBranchingRecordingStarted);
            GlobalStateMachine.Instance.onStopBranchingRecording.AddListener(OnBranchingRecordingStopped);
        }
    }

    private void OnDestroy() {
        if(GlobalStateMachine.Instance) {
            GlobalStateMachine.Instance.onStartBranchingRecording.RemoveListener(OnBranchingRecordingStarted);
            GlobalStateMachine.Instance.onStopBranchingRecording.RemoveListener(OnBranchingRecordingStopped);
        }
    }

    private void LateUpdate() {
        if(!cameraTransform) return;

        var isCarried = carryCanvas && carryCanvas.IsCarried;

        if(carryCanvas && (followMode || isCarried)) {
            carryCanvas.transform.LookAt(cameraTransform);
            carryCanvas.transform.Rotate(0, 180, 0);
            carryCanvas.transform.rotation = Quaternion.Euler(0, carryCanvas.transform.rotation.eulerAngles.y, 0);
        }

        if(followMode) {
            var targetPos = CalculatePosition();
            var posDiff = Vector3.Distance(transform.position, targetPos);

            if(posDiff > minPositionDelta) {
                MoveInFrontOfCamera(targetPos, posDiff);
            }

            var targetRot = Quaternion.LookRotation(transform.position - cameraTransform.position);
            if(Quaternion.Angle(transform.rotation, targetRot) > minRotationDelta) {
                RotateTowardsCamera(targetRot);
            }
        }
    }

    private void MoveInFrontOfCamera(Vector3 targetPos, float distance) {
        transform.position = Vector3.MoveTowards(transform.position, targetPos, speed * distance * Time.deltaTime);
    }

    private void RotateTowardsCamera(Quaternion targetRot) {
        transform.rotation = targetRot;
    }

    public void AdjustDistance(float delta, float min, float max) {
        if(cameraTransform == null) return;
        
        distance = Mathf.Clamp(distance + delta, min, max);
        if(!followMode) {
            var dir = (transform.position - cameraTransform.position);
            dir.y = 0; // Maintain height
            if (dir == Vector3.zero) dir = cameraTransform.forward;
            dir.Normalize();
            
            transform.position = cameraTransform.position + dir * distance;
        }
    }

    private void OnBranchingRecordingStarted() {
        branchingRecordingActive = true;
        if(carryCanvas) carryCanvas.AllowPickup = false;
    }

    private void OnBranchingRecordingStopped() {
        branchingRecordingActive = false;
        ApplyFollowMode();
    }

    private void ApplyFollowMode() {
        if(carryCanvas) carryCanvas.AllowPickup = !followMode && !branchingRecordingActive;
        if(carryCanvas) carryCanvas.UseBounds = !followMode;
        if(toggleAlwaysOnTop) toggleAlwaysOnTop.ForceAlwaysOnTop(followMode);
    }

    private void SnapInFrontOfCamera() {
        if(carryCanvas) carryCanvas.transform.localPosition = Vector3.zero;
        transform.position = CalculatePosition();
        transform.rotation = Quaternion.LookRotation(transform.position - cameraTransform.position);
    }

    private Vector3 CalculatePosition() {
        return cameraTransform.position + cameraTransform.forward * distance;
    }
}