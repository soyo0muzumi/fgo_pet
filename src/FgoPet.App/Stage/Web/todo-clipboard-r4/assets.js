"use strict";
// Geometry and stacking order from the supplied Todo-V art manifest.
const todoVAssets = {
  "width": 760,
  "height": 880,
  "closedHeight": 688,
  "travel": 176,
  "pivots": {
    "clip-ring": [
      362,
      126
    ],
    "clip-jaw-grooved": [
      362,
      238
    ],
    "brass-pencil": [
      636,
      476
    ]
  },
  "hotspots": {
    "clipToggle": {
      "x": 224,
      "y": 48,
      "width": 276,
      "height": 212
    },
    "rows": [
      {
        "index": 0,
        "x": 172,
        "y": 294,
        "width": 372,
        "height": 44
      },
      {
        "index": 1,
        "x": 172,
        "y": 350,
        "width": 372,
        "height": 44
      },
      {
        "index": 2,
        "x": 172,
        "y": 432,
        "width": 372,
        "height": 44
      },
      {
        "index": 3,
        "x": 172,
        "y": 488,
        "width": 372,
        "height": 44
      }
    ],
    "tabs": {
      "ddl": {
        "x": 594,
        "y": 270,
        "width": 54,
        "height": 68
      },
      "today": {
        "x": 594,
        "y": 351,
        "width": 52,
        "height": 65
      },
      "done": {
        "x": 594,
        "y": 423,
        "width": 52,
        "height": 63
      }
    },
    "pocketDropZone": {
      "x": 114,
      "y": 418,
      "width": 496,
      "height": 250
    }
  },
  "layers": [
    {
      "id": "backboard-top",
      "file": "backboard-top.png",
      "rect": {
        "x": 110,
        "y": 190,
        "width": 510,
        "height": 394
      },
      "zIndex": 2
    },
    {
      "id": "backboard-bottom",
      "file": "backboard-bottom.png",
      "rect": {
        "x": 110,
        "y": 360,
        "width": 504,
        "height": 320
      },
      "zIndex": 3
    },
    {
      "id": "pen-loop-back",
      "file": "pen-loop-back.png",
      "rect": {
        "x": 601,
        "y": 450,
        "width": 46,
        "height": 52
      },
      "zIndex": 4
    },
    {
      "id": "tab-ddl",
      "file": "tab-ddl.png",
      "rect": {
        "x": 590,
        "y": 266,
        "width": 62,
        "height": 80
      },
      "zIndex": 5
    },
    {
      "id": "tab-ribbon",
      "file": "tab-ribbon.png",
      "rect": {
        "x": 590,
        "y": 349,
        "width": 52,
        "height": 56
      },
      "zIndex": 5
    },
    {
      "id": "tab-amber",
      "file": "tab-amber.png",
      "rect": {
        "x": 590,
        "y": 347,
        "width": 58,
        "height": 79
      },
      "zIndex": 5
    },
    {
      "id": "tab-sage",
      "file": "tab-sage.png",
      "rect": {
        "x": 590,
        "y": 419,
        "width": 58,
        "height": 77
      },
      "zIndex": 5
    },
    {
      "id": "paper-stack-top",
      "file": "paper-stack-top.png",
      "rect": {
        "x": 137,
        "y": 218,
        "width": 453,
        "height": 346
      },
      "zIndex": 8
    },
    {
      "id": "paper-stack-bottom",
      "file": "paper-stack-bottom.png",
      "rect": {
        "x": 137,
        "y": 352,
        "width": 453,
        "height": 142
      },
      "zIndex": 9
    },
    {
      "id": "paper-perforation",
      "file": "paper-perforation.png",
      "rect": {
        "x": 151,
        "y": 261,
        "width": 422,
        "height": 14
      },
      "zIndex": 10
    },
    {
      "id": "pocket-interior",
      "file": "pocket-interior.png",
      "rect": {
        "x": 118,
        "y": 410,
        "width": 488,
        "height": 54
      },
      "zIndex": 11
    },
    {
      "id": "torn-slip-1",
      "file": "torn-slip-1.png",
      "rect": {
        "x": 165,
        "y": 354,
        "width": 189,
        "height": 122
      },
      "zIndex": 12
    },
    {
      "id": "torn-slip-2",
      "file": "torn-slip-2.png",
      "rect": {
        "x": 336,
        "y": 351,
        "width": 197,
        "height": 122
      },
      "zIndex": 12
    },
    {
      "id": "torn-slip-3",
      "file": "torn-slip-3.png",
      "rect": {
        "x": 252,
        "y": 349,
        "width": 187,
        "height": 114
      },
      "zIndex": 12
    },
    {
      "id": "linen-pocket-front",
      "file": "linen-pocket-front.png",
      "rect": {
        "x": 110,
        "y": 414,
        "width": 504,
        "height": 258
      },
      "zIndex": 14
    },
    {
      "id": "brass-pencil",
      "file": "brass-pencil.png",
      "rect": {
        "x": 620,
        "y": 384,
        "width": 45,
        "height": 240
      },
      "zIndex": 16
    },
    {
      "id": "pen-loop-front",
      "file": "pen-loop-front.png",
      "rect": {
        "x": 606,
        "y": 450,
        "width": 52,
        "height": 52
      },
      "zIndex": 18
    },
    {
      "id": "clip-back-springs",
      "file": "clip-back-springs.png",
      "rect": {
        "x": 228,
        "y": 136,
        "width": 268,
        "height": 121
      },
      "zIndex": 20
    },
    {
      "id": "clip-ring",
      "file": "clip-ring.png",
      "rect": {
        "x": 309,
        "y": 44,
        "width": 105,
        "height": 106
      },
      "zIndex": 21
    },
    {
      "id": "clip-cast-shadow",
      "file": "clip-cast-shadow.png",
      "rect": {
        "x": 224,
        "y": 252,
        "width": 276,
        "height": 24
      },
      "zIndex": 22
    },
    {
      "id": "clip-arch-front",
      "file": "clip-arch-front.png",
      "rect": {
        "x": 224,
        "y": 138,
        "width": 276,
        "height": 84
      },
      "zIndex": 24
    },
    {
      "id": "clip-jaw-grooved",
      "file": "clip-jaw-grooved.png",
      "rect": {
        "x": 220,
        "y": 212,
        "width": 284,
        "height": 52
      },
      "zIndex": 26
    }
  ]
};
