"""Independent spans for binding quantities, selectors, destinations and goals.
No complete abilities, card names or real decks are training inputs."""
def annotate(add):
    for zone in ("library/Library","hand/Hand","graveyard/Grave"):
        for owner in ("your/Own","their/Other"):
            place=f"{owner} {zone}"
            for verb in ("look/Inspect at","inspect/Inspect","exile/Banish"):
                for count in ("x/Variable","#/Amount"):
                    for prep in ("of","from"):
                        add("_",f"{verb} the top/Top {count} cards/Card {prep} {place}")
            for op in ("is at/GE least/GE","is greater/Greater than or/Union equal/Equal to",
                       "equals/Equal or/Union exceeds/Greater","is no/GE less/GE than"):
                for n in ("x/Variable","#/Amount"):
                    for count in ("the number/Count of cards/Card","cards/Card"):
                        add("_",f"if/If {n} {op} {count} in {place}")
            for noun in ("all/All cards/Card in","all/All cards/Card from","","each/All card/Card in"):
                add("_",f"exile/Banish {noun} {place}")
            for ref in ("it/Ref","that/Ref card/Card","the rest/Rest","the others/Rest",
                        "all/All other/Rest cards/Card revealed/Revealed this way"):
                for verb in ("put/Move","place/Move","move/Move"):
                    add("_",f"{verb} {ref} into {place}",f"{verb} {ref} in {place}")
                add("_",f"exile/Banish {ref}")
            for sel in ("up/Max to #/Amount of them/Group","at/Max most/Max #/Amount of those/Group cards/Card"):
                for verb in ("put/Move","place/Move","keep/Move"):
                    add("_",f"{verb} {sel} on top/Top of {place}")
            for ref in ("the rest/Rest","the others/Rest","the remaining/Rest cards/Card"):
                for order in ("in a random/Random order","randomly/Random"):
                    add("_",f"{ref} on the bottom/Bottom of {place} {order}")
            for obj in ("a card/Card with the chosen/Chosen name/Name","the named/Chosen card/Card",
                        "a card/Card with that/Chosen name/Name"):
                for desc in ("cards/Card from the top/Top of","the top/Top cards/Card of"):
                    add("_",f"reveal/Reveal {desc} {place} until/Until you/Self reveal/Reveal {obj}")
    for verb in ("choose/Choose","select/Choose","pick/Choose"):
        add("_",f"{verb} a card/Card name/Name",f"{verb} the name/Name of a card/Card")
    add("_","name/Choose a card/Card")
    for hue in ("white","blue","black","red","green"):
        for binding in ("where","in which"):
            add("_",f"{binding} x/Variable is your/Own devotion/Devotion to {hue}/Color")
    add("_","you/Self win/Win the game/Game","you/Self win/Win this game/Game")
