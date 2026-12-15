0.1.5  
New features:  
Add a toggle to force the rendering to use Forward+ instead of forward for people playing on medium settings. Low settings are unaffected  

---

0.1.4  
New features:  
The snow setting in the config has now been split to three options; snowfall, snow covered plants and snow covered ground (**community request**)

---

0.1.3  
New features:  
Snowfall across the entire map instead of one tiny hill  
Added beams of lights to the lightouse at night (apparently theres actually 2 irl)   
Added a glow to the planets in the planetarium(?) or the astronomy place on the hill

Fixes:  
Lowered device light angle and moved to a hook based system  
Removed library table lamps halo  
Fixed users running the game with HOTCtl would not see dawn work whatsoever  
Removed old device limit for device lights  

---

0.1.2
New features:  
Mushrooms and crystals in the mushroom caves now glow and emit a pink light
Added a light in the cafeteria

Fixes:  
Fixed the glow of the bulb in the lighthouse being visible from above  
Fixed the glow of the ligthouse to properly match the window size and not light up the roof  
Campfires now glow  
Instead of batching nearby string lights in groups based on distance, now every 5th light actually lights up the ground (Fix of an issue where certain bulbs are not accurately lighting where they are). this should not introduce much of an overhead but im not actually on my test system rn so idk  
Change the time at sunset when the lights turn on  
mushroom and crystals always glow but light up only at night  

---

0.1.1

Unity seemed to be deloading the menu background texture after a while, leaving in just floating text over a transparent background
We are now asking it not do unload that texture, and if we find it missing anyway, we rebuild it

---

0.1.0

Initial release