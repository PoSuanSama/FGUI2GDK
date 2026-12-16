using System;
using System.Collections.Generic;
using UnityEngine;

namespace ET
{
    [Serializable]
    public class LayoutFinding
    {
        public string severity;
        public string code;
        public string form;
        public string state;
        public string path;
        public string message;
        public Rect rect;
        public int occurrences;
    }

    [Serializable]
    public class FormSummary
    {
        public string form;
        public string asset;
        public float viewWidth;
        public float viewHeight;
        public int controllerCount;
        public int controllerPages;
        public int snapshots;
        public int visibleObjects;
        public int findings;
    }

    [Serializable]
    public class LayoutReport
    {
        public string generatedAtUtc;
        public string scenario;
        public bool notchMock;
        public float safeAreaInsetPx;
        public int screenWidth;
        public int screenHeight;
        public float rootWidth;
        public float rootHeight;
        public int formsAudited;
        public int snapshots;
        public int visibleObjects;
        public int findingCount;
        public int errorCount;
        public List<FormSummary> forms = new List<FormSummary>();
        public List<LayoutFinding> findings = new List<LayoutFinding>();
    }

    /// <summary>
}

