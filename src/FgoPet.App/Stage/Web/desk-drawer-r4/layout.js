'use strict';
// Layer rectangles and hit regions in DIP from deskDrawerVAssets.json.
const drawerDesign = {
  "open": [
    220,
    560
  ],
  "closed": [
    36,
    110
  ],
  "dragOutDip": 36,
  "sides": {
    "right": {
      "layers": [
        {
          "id": "case",
          "file": "layers/right-case.png",
          "rect": [
            36,
            1,
            184,
            559
          ]
        },
        {
          "id": "liner",
          "file": "layers/right-liner.png",
          "rect": [
            45,
            18,
            169,
            523
          ]
        },
        {
          "id": "rack",
          "file": "layers/right-rack.png",
          "rect": [
            52,
            47,
            156,
            472
          ]
        },
        {
          "id": "focus",
          "file": "layers/right-focus.png",
          "rect": [
            80,
            50,
            105,
            72
          ]
        },
        {
          "id": "todo",
          "file": "layers/right-todo.png",
          "rect": [
            101,
            148,
            63,
            71
          ]
        },
        {
          "id": "chat",
          "file": "layers/right-chat.png",
          "rect": [
            83,
            243,
            98,
            75
          ]
        },
        {
          "id": "journal",
          "file": "layers/right-journal.png",
          "rect": [
            105,
            341,
            54,
            73
          ]
        },
        {
          "id": "settings",
          "file": "layers/right-settings.png",
          "rect": [
            100,
            438,
            64,
            72
          ]
        },
        {
          "id": "hardware",
          "file": "layers/right-hardware.png",
          "rect": [
            42,
            7,
            173,
            544
          ]
        },
        {
          "id": "pull",
          "file": "layers/right-pull.png",
          "rect": [
            2,
            225,
            34,
            110
          ]
        },
        {
          "id": "legends",
          "file": "layers/right-legends.png",
          "rect": [
            83,
            18,
            62,
            499
          ]
        }
      ],
      "slots": [
        {
          "id": "focus",
          "rect": [
            53,
            47,
            154,
            84
          ]
        },
        {
          "id": "todo",
          "rect": [
            53,
            144,
            154,
            84
          ]
        },
        {
          "id": "chat",
          "rect": [
            53,
            241,
            154,
            84
          ]
        },
        {
          "id": "journal",
          "rect": [
            53,
            338,
            154,
            84
          ]
        },
        {
          "id": "settings",
          "rect": [
            53,
            435,
            154,
            84
          ]
        }
      ],
      "handle": [
        0,
        225,
        36,
        110
      ]
    },
    "left": {
      "layers": [
        {
          "id": "case",
          "file": "layers/left-case.png",
          "rect": [
            0,
            1,
            184,
            559
          ]
        },
        {
          "id": "liner",
          "file": "layers/left-liner.png",
          "rect": [
            6,
            18,
            169,
            523
          ]
        },
        {
          "id": "rack",
          "file": "layers/left-rack.png",
          "rect": [
            12,
            47,
            156,
            472
          ]
        },
        {
          "id": "focus",
          "file": "layers/left-focus.png",
          "rect": [
            38,
            50,
            105,
            72
          ]
        },
        {
          "id": "todo",
          "file": "layers/left-todo.png",
          "rect": [
            59,
            148,
            63,
            71
          ]
        },
        {
          "id": "chat",
          "file": "layers/left-chat.png",
          "rect": [
            41,
            243,
            98,
            75
          ]
        },
        {
          "id": "journal",
          "file": "layers/left-journal.png",
          "rect": [
            63,
            341,
            54,
            73
          ]
        },
        {
          "id": "settings",
          "file": "layers/left-settings.png",
          "rect": [
            58,
            438,
            64,
            72
          ]
        },
        {
          "id": "hardware",
          "file": "layers/left-hardware.png",
          "rect": [
            5,
            7,
            173,
            544
          ]
        },
        {
          "id": "pull",
          "file": "layers/left-pull.png",
          "rect": [
            184,
            225,
            34,
            110
          ]
        },
        {
          "id": "legends",
          "file": "layers/left-legends.png",
          "rect": [
            74,
            18,
            63,
            499
          ]
        }
      ],
      "slots": [
        {
          "id": "focus",
          "rect": [
            13,
            47,
            154,
            84
          ]
        },
        {
          "id": "todo",
          "rect": [
            13,
            144,
            154,
            84
          ]
        },
        {
          "id": "chat",
          "rect": [
            13,
            241,
            154,
            84
          ]
        },
        {
          "id": "journal",
          "rect": [
            13,
            338,
            154,
            84
          ]
        },
        {
          "id": "settings",
          "rect": [
            13,
            435,
            154,
            84
          ]
        }
      ],
      "handle": [
        184,
        225,
        36,
        110
      ]
    }
  }
};
