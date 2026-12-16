// Aftermath — simulation-driven humanoid character visuals.
using UnityEngine;

namespace Aftermath.Prototype
{
    // Presentation only: the same LocalActors movement used by sprites drives this
    // component. The model is a child, so turning it never rotates the logical actor.
    [DisallowMultipleComponent]
    public sealed class CharacterHumanoidAnimator : MonoBehaviour
    {
        public const string SpeedParameter = "Speed";
        public const float MovementDeadZone = .05f;
        public const float SpeedDamping = .12f;
        public const float TurnSpeed = 540f;
        static readonly int SpeedHash = Animator.StringToHash(SpeedParameter);

        Animator animator;
        Transform pivot;
        SpriteRenderer debugMarker;
        Renderer[] modelRenderers;
        bool[] originalForceRenderingOff;
        float speed, facing, yawOffset, footOffset, jogReferenceSpeed;
        public bool HasArtwork => animator != null;
        public float MovementSpeed => speed;

        public bool Configure(GameObject modelPrefab, RuntimeAnimatorController controller,
            SpriteRenderer marker, float modelScale, float modelYawOffset, float footHeightOffset,
            float referenceJogSpeed)
        {
            debugMarker=marker;
            if(debugMarker!=null)debugMarker.enabled=true;
            if(modelPrefab==null || controller==null || marker==null)return false;
            yawOffset=modelYawOffset;
            footOffset=footHeightOffset;
            jogReferenceSpeed=Mathf.Max(.1f,referenceJogSpeed);

            var visual=new GameObject("Humanoid Visual");
            pivot=visual.transform;
            pivot.SetParent(transform,false);
            pivot.localScale=Vector3.one*Mathf.Max(.01f,modelScale);
            var model=Instantiate(modelPrefab,pivot,false);
            var candidate=model.GetComponentInChildren<Animator>(true);
            if(candidate==null || !candidate.isActiveAndEnabled || candidate.avatar==null ||
               !candidate.avatar.isValid || !candidate.avatar.isHuman){
                return Reject(visual,"Model needs an active Animator with a valid Humanoid Avatar.");
            }
            candidate.applyRootMotion=false;
            candidate.runtimeAnimatorController=controller;
            bool hasSpeed=false;
            foreach(var parameter in candidate.parameters)
                if(parameter.nameHash==SpeedHash && parameter.type==AnimatorControllerParameterType.Float)
                    hasSpeed=true;
            if(!hasSpeed)return Reject(visual,"Controller needs a Float parameter named Speed.");

            // Meshes are purely visual, like our buildings. Do not introduce physics
            // into the simulation when someone assigns a prefab with colliders.
            foreach(var body in model.GetComponentsInChildren<Rigidbody>(true)){
                body.isKinematic=true;
                body.detectCollisions=false;
            }
            foreach(var collider in model.GetComponentsInChildren<Collider>(true))collider.enabled=false;

            animator=candidate;
            animator.updateMode=AnimatorUpdateMode.UnscaledTime;
            animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            modelRenderers=model.GetComponentsInChildren<Renderer>(true);
            originalForceRenderingOff=new bool[modelRenderers.Length];
            for(int i=0;i<modelRenderers.Length;i++)originalForceRenderingOff[i]=modelRenderers[i].forceRenderingOff;
            SetDebugMode(false);
            ResetForSpawn(0,transform.position.y-WorldPlane.MarkerHeight);
            return true;
        }

        bool Reject(GameObject visual,string reason)
        {
            Debug.LogWarning("Aftermath: "+gameObject.name+" humanoid fallback to marker. "+reason,this);
            visual.SetActive(false);
            if(Application.isPlaying)Destroy(visual);else DestroyImmediate(visual);
            pivot=null;
            return false;
        }

        public void SetDebugMode(bool show)
        {
            if(debugMarker!=null)debugMarker.enabled=show||!HasArtwork;
            // Keep the Animator active, so debug mode does not disrupt simulation-driven
            // locomotion or lose its state. Hide only the model's rendered geometry.
            if(modelRenderers==null)return;
            for(int i=0;i<modelRenderers.Length;i++)
                if(modelRenderers[i]!=null)modelRenderers[i].forceRenderingOff=show||originalForceRenderingOff[i];
        }

        public void ResetForSpawn(int id,float groundHeight,bool recycled=false)
        {
            if(!HasArtwork)return;
            // Cosmetic variation must not consume simulation RNG.
            facing=(id&int.MaxValue)%8*45f;
            speed=0f;
            // Pooled zombies must start at the default locomotion state, not resume
            // the previous occupant's pose or animation phase.
            if(recycled)animator.Rebind();
            animator.SetFloat(SpeedHash,0f);
            animator.speed=1f;
            ApplyPose(groundHeight);
            if(recycled&&Application.isPlaying)animator.Update(0f);
        }

        public void Tick(Vector2 displacement,float dt,float groundHeight)
        {
            if(!HasArtwork||dt<=0f)return;
            float target=MeasuredSpeed(displacement,dt);
            speed=SmoothSpeed(speed,target,dt);
            if(target>0f)facing=Mathf.MoveTowardsAngle(facing,FacingYaw(displacement),TurnSpeed*dt);
            animator.SetFloat(SpeedHash,speed);
            ApplyPose(groundHeight);
        }

        // The game uses its own pause / 1x / 3x / 8x controls, not Time.timeScale.
        // Above the final blend threshold, increase cadence without changing AI speed.
        public void SetPlaybackRate(float simulationRate)
        {
            if(HasArtwork)animator.speed=PlaybackRate(simulationRate,speed,jogReferenceSpeed);
        }

        void ApplyPose(float groundHeight)
        {
            var position=transform.position;
            pivot.SetPositionAndRotation(new Vector3(position.x,groundHeight+footOffset,position.z),
                Quaternion.Euler(0f,facing+yawOffset,0f));
        }

        public static float MeasuredSpeed(Vector2 displacement,float dt)
        {
            if(dt<=0f)return 0f;
            float measured=displacement.magnitude/dt;
            return measured<MovementDeadZone?0f:measured;
        }

        public static float SmoothSpeed(float previous,float target,float dt)
        {
            if(dt<=0f)return previous;
            float next=Mathf.Lerp(previous,target,1f-Mathf.Exp(-dt/SpeedDamping));
            return target==0f && next<MovementDeadZone?0f:next;
        }

        public static float FacingYaw(Vector2 displacement) =>
            Mathf.Atan2(displacement.x,displacement.y)*Mathf.Rad2Deg;

        public static float PlaybackRate(float simulationRate,float movementSpeed,float referenceJogSpeed) =>
            Mathf.Max(0f,simulationRate)*Mathf.Max(1f,movementSpeed/Mathf.Max(.1f,referenceJogSpeed));
    }
}
