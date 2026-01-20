using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Utils;

public class VRCanvas : MonoBehaviour {
    [SerializeField] private Button pinButton;
    [SerializeField] private CarryCanvas carryCanvas;
    [SerializeField] public float distance = 1.5f;
    [SerializeField] public float speed = 10f;
    [Tooltip("Minimum distance camera must move before HUD updates position.")] 
    [SerializeField] private float minPositionDelta = 0.01f; 
    [Tooltip("Minimum angle camera must rotate before HUD updates rotation.")]
    [SerializeField] private float minRotationDelta = 1.0f;
    
    private Transform cameraTransform;
    private bool isPinned;


    private void Awake() {
        pinButton?.onClick.AddListener(() => {
            isPinned = !isPinned;
            carryCanvas.AllowPickup = isPinned;
        });
    }

    private void Start() {
        var mainCamera = Camera.main;
        if(mainCamera != null) cameraTransform = mainCamera.transform;
        
        transform.position = CalculatePosition();
    }

    private void LateUpdate() {
        if(cameraTransform == null) return;

        if(isPinned && carryCanvas) {
            carryCanvas.transform.LookAt(cameraTransform);
            carryCanvas.transform.Rotate(0, 180, 0);
            carryCanvas.transform.rotation = Quaternion.Euler(0, carryCanvas.transform.rotation.eulerAngles.y, 0);
        }
        else {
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

    private Vector3 CalculatePosition() {
        return cameraTransform.position + cameraTransform.forward * distance;
    }
}

