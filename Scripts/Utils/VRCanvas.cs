using UnityEngine;

public class VRCanvas : MonoBehaviour {
    [SerializeField] public float distance = 1.5f;
    [SerializeField] public float speed = 10f;
    
    private Transform cameraTransform;


    private void Start() {
        cameraTransform = Camera.main.transform;
        transform.position = CalculatePosition();
    }

    private void Update() {
        MoveInFrontOfCamera();
        RotateTowardsCamera();
    }

    private void MoveInFrontOfCamera() {
        var pos = CalculatePosition();
        var distance = Vector3.Distance(transform.position, pos);
        transform.position = Vector3.MoveTowards(transform.position, pos, speed * distance * Time.deltaTime);
    }

    private void RotateTowardsCamera() {
        transform.rotation = Quaternion.LookRotation(transform.position - cameraTransform.position);
    }

    private Vector3 CalculatePosition() {
        return cameraTransform.position + cameraTransform.forward * distance;
    }
}

