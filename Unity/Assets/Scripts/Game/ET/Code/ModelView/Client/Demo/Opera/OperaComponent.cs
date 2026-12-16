using System;

using UnityEngine;

namespace ET.Client
{
	[ComponentOf(typeof(Scene))]
	[EnableMethod]
	public class OperaComponent: Entity, IAwake, IUpdate
    {
        public Vector3 ClickPoint;

	    public int mapMask;

	    public Ray ScreenPointToRay(Vector2 screenPosition)
	    {
		    return global::Game.GameEntry.Camera.CurrentSceneCamera.ScreenPointToRay(screenPosition);
	    }
    }
}
