using System;
using System.Collections;
using System.Runtime.ExceptionServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

public class PlayerController : MonoBehaviour
{
    [SerializeField]
    private Collider _playerCollider;

    private Rigidbody _rb;
    private GameManager gameManager;

    public Collider PlayerCollider => _playerCollider;

    #region Movement
    [Serializable]
    private class Movement
    {
        public float _moveSpeed;
        public float _rotationSpeed;
        public float _biteRotationSpeed;
        public float _backwardsRotationSpeed;
        public float _sprintMultiplier;
        public float _minSnapAngle;
    }
    [SerializeField] private Movement _movement;

    private Vector2 _moveInput = Vector2.zero;
    private Vector2 _prevMoveInput = Vector2.zero;
    private float _moveMultiplier = 1.0f;
    #endregion

    #region Jumping
    [Serializable]
    private class Jumping
    {
        public Vector3 _groundingCheckDistance;
        public Vector3 _canJumpCheckDistance;
        public float _jumpForce;
        public float _coyoteTimeLength;
        public PhysicsMaterial _zeroFrictionMaterial;
    }
    [SerializeField] private Jumping _jumping;

    private bool _grounded = true;
    private bool _canJump = false;
    private bool _isJumping = false;
    private bool _coyoteTimeStarted = false;
    #endregion

    #region Biting
    [Serializable]
    private class Biting
    {
        public float _overlapBoxZCenter;
        public Vector3 _overlapBoxHalfWidth;
        public Vector3 _hingeAnchor;
        public Vector3 _pushInertiaTensor = Vector3.one;
        public Vector3 _pullInertiaTensor = Vector3.one;
        public GameObject _biteInfoObject;
        public float _autoBreakWaitTime;
    }
    [SerializeField] private Biting _biting;

    private bool _autoBreakBiteStarted;
    private bool _canBite = true;
    private HingeJoint _hj;
    #endregion

    #region Camera
    [Serializable]
    private class CameraControls
    {
        public Camera _camera;
        public Transform _lookPoint;
    }
    [SerializeField] private CameraControls _camera;

    private Vector2 _lookMin = new Vector2(.25f, -.25f);
    private Vector2 _lookMax = new Vector2(2.25f, -2.25f);
    private Vector2 _lookStep;
    private float _zoomCount = 50.0f;
    private float _zoomMax = 50.0f;
    #endregion

    #region Audio
    [Serializable]
    private class PlayerAudio
    {
        public AudioSource _audioSource;
        public AudioClip _jumpClip;
        public AudioClip _biteClip;
        public AudioClip _collectClip;
    }
    [SerializeField] private PlayerAudio _audio;
    #endregion

    void Start()
    {
        _rb = GetComponent<Rigidbody>();
        Cursor.lockState = CursorLockMode.Locked;
        _lookStep = new Vector2((_lookMax.x - _lookMin.x) / _zoomMax * -1.0f, (_lookMax.y - _lookMin.y) / _zoomMax * -1.0f);
        _biting._biteInfoObject?.SetActive(false);
        Zoom();
        gameManager = GameManager.Instance;
        gameManager.SetPlayerController(this);
    }

    void Update()
    {
        if (_biting._biteInfoObject != null)
        {
            _biting._biteInfoObject.SetActive(_hj == null && CanBiteRayCast());
        }
    }

    private void FixedUpdate()
    {
        // check if grounded
        SetGrounded(GroundedRayCasts());
        // check if can jump
        SetCanJump(CanJumpRayCasts());

        BiteUpdate();
        MovementUpdate();
    }

    private void BiteUpdate()
    {
        if (_hj != null && !_grounded)
        {
            StartCoroutine(WaitDestroyHingeJoint());
        }
    }

    #region movement updates
    private void MovementUpdate()
    {
        if (_moveInput == Vector2.zero)
        {
            ResetVelocity(_rb);
        }
        else
        {
            if (_hj != null)
            {
                BiteMovementUpdate();
            }
            else
            {
                ForwardsMovementUpdate();
            }
        }
        _prevMoveInput = _moveInput;
    }

    private void ForwardsMovementUpdate(bool rotSnapping = true, float rotationSpeed = default)
    {
        if (rotationSpeed == default)
        {
            rotationSpeed = _movement._rotationSpeed;
        }

        // rotation
        Vector3 cameraForward = new Vector3(_camera._camera.transform.forward.x, 0, _camera._camera.transform.forward.z).normalized;
        Quaternion desiredRot = Quaternion.LookRotation(new Vector3(_moveInput.x, 0, _moveInput.y), Vector3.up);
        desiredRot *= Quaternion.LookRotation(cameraForward, Vector3.up);
        Quaternion rotation;
        if (
            rotSnapping && (
                _prevMoveInput == Vector2.zero ||
                Quaternion.Angle(transform.rotation, desiredRot) >= _movement._minSnapAngle
        ))
        {
            rotation = Quaternion.RotateTowards(
                transform.rotation,
                desiredRot,
                360);
        }
        else
        {
            rotation = Quaternion.RotateTowards(
                transform.rotation,
                desiredRot,
                rotationSpeed * Time.fixedDeltaTime);
        }

        if (_moveInput != Vector2.zero)
        {
            _rb.MoveRotation(rotation);
        }

        // position
        Vector3 deltaPos = transform.forward * Vector2.ClampMagnitude(_moveInput, 1).magnitude * _movement._moveSpeed * _moveMultiplier * Time.fixedDeltaTime;
        // TODO: Finish collision testing
        RaycastHit rayInfo;
        if (Physics.Raycast(transform.position, deltaPos, out rayInfo, deltaPos.magnitude))
        {
            deltaPos = rayInfo.point - transform.position - transform.forward * _biting._hingeAnchor.z;
        }

        if (_moveInput != Vector2.zero)
        {
            _rb.MovePosition(transform.position + deltaPos);
        }
    }

    private void BackwardsMovementUpdate(bool rotSnapping = true, float rotationSpeed = default)
    {
        if (rotationSpeed == default)
        {
            rotationSpeed = _movement._backwardsRotationSpeed;
        }

        // rotation
        Vector3 cameraForward = new Vector3(_camera._camera.transform.forward.x, 0, _camera._camera.transform.forward.z).normalized;
        Quaternion desiredRot = Quaternion.LookRotation(new Vector3(-_moveInput.x, 0, -_moveInput.y), Vector3.up);
        desiredRot *= Quaternion.LookRotation(cameraForward, Vector3.up);
        Quaternion rotation;
        if (
            rotSnapping && (
                _prevMoveInput == Vector2.zero ||
                Quaternion.Angle(transform.rotation, desiredRot) >= _movement._minSnapAngle
        ))
        {
            rotation = Quaternion.RotateTowards(
                transform.rotation,
                desiredRot,
                360);
        }
        else
        {
            rotation = Quaternion.RotateTowards(
                transform.rotation,
                desiredRot,
                rotationSpeed * Time.fixedDeltaTime);
        }

        // position
        Vector3 position = transform.position;
        position += -transform.forward * Vector2.ClampMagnitude(_moveInput, 1).magnitude * _movement._moveSpeed * _moveMultiplier * Time.fixedDeltaTime;
        if (_moveInput != Vector2.zero)
        {
            _rb.MoveRotation(rotation);
            _rb.MovePosition(position);
        }
    }

    private void BiteMovementUpdate()
    {
        Vector3 cameraForward = new Vector3(_camera._camera.transform.forward.x, 0, _camera._camera.transform.forward.z).normalized;
        Quaternion desiredRot = Quaternion.LookRotation(new Vector3(_moveInput.x, 0, _moveInput.y), Vector3.up);
        desiredRot *= Quaternion.LookRotation(cameraForward, Vector3.up);

        if (Quaternion.Angle(transform.rotation, desiredRot) > 95)
        {
            if(_hj.connectedBody != null)
            {
                _hj.connectedBody.inertiaTensor = _biting._pullInertiaTensor;
            }
            BackwardsMovementUpdate(false, _movement._biteRotationSpeed);
        }
        else if (Quaternion.Angle(transform.rotation, desiredRot) < 85)
        {
            if(_hj.connectedBody != null)
            {
                _hj.connectedBody.inertiaTensor = _biting._pushInertiaTensor;
            }
            ForwardsMovementUpdate(false, _movement._biteRotationSpeed);
        }
    }
    #endregion

    #region casts
    private bool GroundedRayCasts()
    {
        return Physics.Raycast(
                _playerCollider.transform.position + _playerCollider.transform.forward * _jumping._groundingCheckDistance.z,
                -_playerCollider.transform.up,
                _jumping._groundingCheckDistance.y) ||
            Physics.Raycast(
                _playerCollider.transform.position + _playerCollider.transform.forward * -_jumping._groundingCheckDistance.z,
                -_playerCollider.transform.up,
                _jumping._groundingCheckDistance.y) ||
            Physics.Raycast(
                _playerCollider.transform.position + _playerCollider.transform.right * _jumping._groundingCheckDistance.x,
                -_playerCollider.transform.up,
                _jumping._groundingCheckDistance.y) ||
            Physics.Raycast(
                _playerCollider.transform.position + _playerCollider.transform.right * -_jumping._groundingCheckDistance.x,
                -_playerCollider.transform.up,
                _jumping._groundingCheckDistance.y
        );
    }

    private bool CanJumpRayCasts()
    {
        return Physics.Raycast(
                _playerCollider.transform.position + _playerCollider.transform.forward * _jumping._canJumpCheckDistance.z,
                -_playerCollider.transform.up,
                _jumping._canJumpCheckDistance.y) ||
            Physics.Raycast(
                _playerCollider.transform.position + _playerCollider.transform.forward * -_jumping._canJumpCheckDistance.z,
                -_playerCollider.transform.up,
                _jumping._canJumpCheckDistance.y) ||
            Physics.Raycast(
                _playerCollider.transform.position + _playerCollider.transform.right * _jumping._canJumpCheckDistance.x,
                -_playerCollider.transform.up,
                _jumping._canJumpCheckDistance.y) ||
            Physics.Raycast(
                _playerCollider.transform.position + _playerCollider.transform.right * -_jumping._canJumpCheckDistance.x,
                -_playerCollider.transform.up,
                _jumping._canJumpCheckDistance.y);
    }

    private bool CanBiteRayCast(out RaycastHit rayInfo)
    {
        return Physics.BoxCast(
            _playerCollider.transform.position,
            _biting._overlapBoxHalfWidth,
            _playerCollider.transform.forward,
            out rayInfo,
            _playerCollider.transform.rotation,
            _biting._overlapBoxZCenter);
    }

    private bool CanBiteRayCast()
    {
        return Physics.BoxCast(
            _playerCollider.transform.position,
            _biting._overlapBoxHalfWidth,
            _playerCollider.transform.forward,
            _playerCollider.transform.rotation,
            _biting._overlapBoxZCenter);
    }
    #endregion

    private void SetGrounded(bool grounded)
    {
        if (_grounded == grounded)
        {
            return;
        }

        _grounded = grounded;

        if (grounded)
        {
            _playerCollider.material = null;
            _isJumping = false;
            _canBite = true;
        }
        else
        {
            StartCoroutine(WaitCoyoteTime());
        }
    }

    private void SetCanJump(bool canJump)
    {
        if (_canJump == canJump)
        {
            return;
        }

        if (_hj != null)
        {
            _canJump = false;
            return;
        }

        _canJump = canJump;
    }

    public void OnMove(InputAction.CallbackContext context)
    {
        _moveInput = context.ReadValue<Vector2>();
    }

    public void OnSprint(InputAction.CallbackContext context)
    {
        if (context.performed)
        {
            _moveMultiplier *= _movement._sprintMultiplier;
            Debug.Log(_moveMultiplier);
        }
        else if (context.canceled)
        {
            _moveMultiplier /= _movement._sprintMultiplier;
            Debug.Log(_moveMultiplier);
        }
    }

    public void OnJump(InputAction.CallbackContext context)
    {
        if (context.performed && (_canJump || (_coyoteTimeStarted && !_isJumping)))
        {
            _isJumping = true;
            _playerCollider.material = _jumping._zeroFrictionMaterial;
            _rb.linearVelocity = new Vector3(_rb.angularVelocity.x, 0, _rb.angularVelocity.x);
            _rb.AddForce(transform.up * _jumping._jumpForce);
            SetCanJump(false);
            _audio._audioSource.clip = _audio._jumpClip;
            _audio._audioSource.Play();
        }
    }

    private IEnumerator WaitCoyoteTime()
    {
        if (!_coyoteTimeStarted)
        {
            _coyoteTimeStarted = true;
            yield return new WaitForSeconds(_jumping._coyoteTimeLength);
            _coyoteTimeStarted = false;
        }
    }

    public void OnAttack(InputAction.CallbackContext context)
    {
        if (context.performed && _canBite)
        {
            DestroyHingeJoint();
            RaycastHit rayInfo;
            if (CanBiteRayCast(out rayInfo))
            {
                Debug.Log(rayInfo.collider.gameObject);
                Rigidbody rbOther = rayInfo.collider.gameObject.GetComponent<Rigidbody>();
                _hj = gameObject.AddComponent<HingeJoint>();
                _hj.anchor = _biting._hingeAnchor;
                _hj.axis = transform.up;
                if (rbOther != null)
                {
                    rbOther.automaticInertiaTensor = false;
                    _hj.connectedBody = rbOther;
                    _hj.enableCollision = true;
                }

                _audio._audioSource.clip = _audio._biteClip;
                _audio._audioSource.Play();
            }
        }
        else if (context.canceled)
        {
            DestroyHingeJoint();
        }
    }

    private IEnumerator WaitDestroyHingeJoint()
    {
        if (!_autoBreakBiteStarted)
        {
            _autoBreakBiteStarted = true;
            yield return new WaitForSeconds(_biting._autoBreakWaitTime);
            if(!_grounded){ 
                DestroyHingeJoint();
                _canBite = false;
            }
            _autoBreakBiteStarted = false;
        }
    }

    private void DestroyHingeJoint()
    {
        if (_hj != null)
        {
            if (_hj.connectedBody != null)
            {
                ResetVelocity(_hj.connectedBody);
                _hj.connectedBody.automaticInertiaTensor = true;
            }
            ResetVelocity(_rb);
            Destroy(_hj);
            _hj = null;

        }
    }

    private void ResetVelocity(Rigidbody rigidbody, bool resetLinearY = false)
    {
        rigidbody.linearVelocity = Vector3.Scale(rigidbody.linearVelocity, resetLinearY ? Vector3.zero : Vector3.up);
        rigidbody.angularVelocity = Vector3.zero;
    }

    public void OnZoom(InputAction.CallbackContext context)
    {
        float zoom = context.ReadValue<Vector2>().y;
        if (zoom == 0.0f) return;
        _zoomCount += zoom;
        if (_zoomCount > _zoomMax)
        {
            _zoomCount = _zoomMax;
            return;
        }
        else if (_zoomCount < 0.0f)
        {
            _zoomCount = 0.0f;
            return;
        }
        Zoom();
    }

    private void Zoom()
    {
        float lookY = (_lookStep.x * _zoomCount) + _lookMax.x;
        float lookZ = (_lookStep.y * _zoomCount) + _lookMax.y;
        _camera._lookPoint.SetLocalPositionAndRotation(new Vector3(0.0f, lookY, lookZ), Quaternion.identity);
    }

    public void Pause(InputAction.CallbackContext context)
    {
        if (context.performed)
        {
            if (!gameManager.paused)
            {
                gameManager.PauseGame();
            }
            else gameManager.ResumeGame();
        }
    }

    public void PauseMovement()
    {
        _moveInput = Vector2.zero;
    }

    public void CollectCheese()
    {
        _audio._audioSource.clip = _audio._collectClip;
        _audio._audioSource.Play();
    }

    void OnDrawGizmosSelected()
    {
        // can jump
        Gizmos.color = Color.green;
        Gizmos.DrawLine(
            _playerCollider.transform.position + _playerCollider.transform.forward * _jumping._canJumpCheckDistance.z,
            _playerCollider.transform.position + _playerCollider.transform.forward * _jumping._canJumpCheckDistance.z + -_playerCollider.transform.up * _jumping._canJumpCheckDistance.y
            );
        Gizmos.DrawLine(
            _playerCollider.transform.position + _playerCollider.transform.forward * -_jumping._canJumpCheckDistance.z,
            _playerCollider.transform.position + _playerCollider.transform.forward * -_jumping._canJumpCheckDistance.z + -_playerCollider.transform.up * _jumping._canJumpCheckDistance.y
        );
        Gizmos.DrawLine(
            _playerCollider.transform.position + _playerCollider.transform.right * _jumping._canJumpCheckDistance.x,
            _playerCollider.transform.position + _playerCollider.transform.right * _jumping._canJumpCheckDistance.x + -_playerCollider.transform.up * _jumping._canJumpCheckDistance.y
        );
        Gizmos.DrawLine(
            _playerCollider.transform.position + _playerCollider.transform.right * -_jumping._canJumpCheckDistance.x,
            _playerCollider.transform.position + _playerCollider.transform.right * -_jumping._canJumpCheckDistance.x + -_playerCollider.transform.up * _jumping._canJumpCheckDistance.y
        );

        // grounded
        Gizmos.color = Color.red;
        Gizmos.DrawLine(
            _playerCollider.transform.position + _playerCollider.transform.forward * _jumping._groundingCheckDistance.z,
            _playerCollider.transform.position + _playerCollider.transform.forward * _jumping._groundingCheckDistance.z + -_playerCollider.transform.up * _jumping._groundingCheckDistance.y
            );
        Gizmos.DrawLine(
            _playerCollider.transform.position + _playerCollider.transform.forward * -_jumping._groundingCheckDistance.z,
            _playerCollider.transform.position + _playerCollider.transform.forward * -_jumping._groundingCheckDistance.z + -_playerCollider.transform.up * _jumping._groundingCheckDistance.y
        );
        Gizmos.DrawLine(
            _playerCollider.transform.position + _playerCollider.transform.right * _jumping._groundingCheckDistance.x,
            _playerCollider.transform.position + _playerCollider.transform.right * _jumping._groundingCheckDistance.x + -_playerCollider.transform.up * _jumping._groundingCheckDistance.y
        );
        Gizmos.DrawLine(
            _playerCollider.transform.position + _playerCollider.transform.right * -_jumping._groundingCheckDistance.x,
            _playerCollider.transform.position + _playerCollider.transform.right * -_jumping._groundingCheckDistance.x + -_playerCollider.transform.up * _jumping._groundingCheckDistance.y
        );

        // bite
        Gizmos.color = Color.cyan;
        Gizmos.matrix = Matrix4x4.Translate(_playerCollider.transform.position) * Matrix4x4.Rotate(_playerCollider.transform.rotation);
        Gizmos.DrawWireCube(
            new Vector3(0, 0, _biting._overlapBoxZCenter),
            _biting._overlapBoxHalfWidth * 2);
        Gizmos.matrix = Matrix4x4.identity;
        Gizmos.color = Color.blue;
        Gizmos.DrawLine(
            transform.TransformPoint(_biting._hingeAnchor),
            transform.TransformPoint(_biting._hingeAnchor) + transform.up * 0.25f
            );
    }
}
