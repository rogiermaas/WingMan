# WingMan 1.1.15

- The PMDG 737 setup check asks before enabling cockpit data. Finish your flight before restarting MSFS if the option was changed.
- Ground services are a limited experiment between compatible, sharing pilots on the test relay. Both must be on the ground within 1.5 NM, at normal simulation speed and at most 45 kt. Select the pilot, then click their ground status for a live north-up diagram and vehicle counts. Following is unnecessary.
- The display distinguishes taxiing, parking and active services. A stand depends on the sender's GSX data. Jetway status is shown schematically where available. WingMan never actuates a jetway.
- The test exchanges short-lived ground vehicle identifiers, installed model titles, relative positions, headings, service flags, stand and associated jetway data. No GSX software or assets are included. The optional MSFS view requires matching local models. Read only keeps the diagram without creating vehicles. Disable Followable to stop exchanging ground data.
- For a private relay test, set WINGMAN_GROUND_PILOTS to a comma-separated list of pilot display names. This is a feature filter, not an authentication mechanism. Use -ground-sync only on a test relay where all compatible pilots should participate. The feature is off by default.
