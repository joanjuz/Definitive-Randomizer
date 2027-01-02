// SPDX-License-Identifier: GPL-3.0-only
// Mechanics of Diamond, Platinum and HeartGold that need code of their own (Thumb, ARMv5TE).
//
// The block is loaded by the game itself in the free part of its instruction memory (ITCM): it is a longer first autoload section of the
// ARM9. Names in capitals are the addresses of each game (see generate.py). The configuration at the start is written by the application;
// a mechanic that is not configured does nothing even if its hook is there.

config:             // see Gen4Code.cs
    .space 0x5E0
// +0x08 u16 experience percent (0 = as in the game)      +0x0A u16 tries for a shiny Pokemon (0 or 1 = as in the game)
// +0x10 u8[9] level caps, by badges (0 in the first = none); after the League there is none
// +0x22 u16 endless candy, +0x24 endless repel, +0x26 endless cure (item numbers, 0 = none)
// +0x28 item that remembers moves, +0x2A item that changes nicknames, +0x2C mint (not given: it is sold)
// +0x30 u16 messages: repel on, repel off, cure
// +0x40 u32 tries already made (runtime), +0x44 u16 pictures since the last level of a candy (runtime)
// +0x80 {u16 item, u16 badges + 1}[48] what the main counter of the shops sells (read by the game itself)
// +0x60 u32 list of the special shop that is open (runtime), +0x64 u32 products of the special shops before it (runtime)
// +0x140 u8[72] a bit for each item without a limit of purchases
// +0x68 u16 trainer of the last battle, +0x6A u16 file of the team it brought (runtime)
// +0x190 {u16 trainer, u16 first file of its other teams | how many << 14}[160] and a row of zeros
// +0x418 {u32 from the menu, u32 with the button, u32 can it be used}[32] the uses of the items: the ones of the game and one more
// +0x598 u16[32] offset of each entry of this block

// ---------------------------------------------------------------- shared
// r0 = highest level of the player now.
level_cap:
    push {r4, lr}
    bl SAVE_POINTER
    bl TRAINER_INFO
    adds r4, r0, #0
    ldrb r0, [r4, #0x1a]
    bl count_bits
    ldrb r1, [r4, #0x1d]
    lsls r1, r1, #31
    bne level_cap_none
level_cap_read:
    ldr r1, =config
    adds r1, r1, r0
    ldrb r0, [r1, #0x10]
    pop {r4, pc}
level_cap_none:
    movs r0, #100
    pop {r4, pc}

count_bits:
    movs r1, #0
count_bits_next:
    lsrs r0, r0, #1
    bcc count_bits_zero
    adds r1, r1, #1
count_bits_zero:
    cmp r0, #0
    bne count_bits_next
    adds r0, r1, #0
    bx lr

// r0 = personality; r0 = 1 when it is shiny for the player.
is_shiny:
    push {r4, lr}
    adds r4, r0, #0
    bl SAVE_POINTER
    bl TRAINER_INFO
    ldr r0, [r0, #0x10]
    eors r0, r4
    lsrs r1, r0, #16
    eors r0, r1
    lsls r0, r0, #16
    lsrs r0, r0, #19
    beq is_shiny_yes
    movs r0, #0
    pop {r4, pc}
is_shiny_yes:
    movs r0, #1
    pop {r4, pc}

// ---------------------------------------------------------------- experience of a battle
// Replaces «ldr r1, [sp, #NEW_EXP]; ldr r0, [sp, #TOTAL_EXP]»: the experience the Pokemon r6 has and what it is about to win.
experience:
    push {r4, r5, r6, r7, lr}
    ldr r4, [sp, #TOTAL_EXP+20]
    ldr r5, =config
    ldrh r1, [r5, #0x08]
    cmp r1, #0
    beq experience_cap
    cmp r4, #0
    beq experience_done
    adds r0, r4, #0
    muls r0, r1, r0
    movs r1, #100
    blx DIVIDE
    adds r4, r0, #0
    bne experience_cap
    movs r4, #1
experience_cap:
    ldrb r0, [r5, #0x10]
    cmp r0, #0
    beq experience_done
    bl level_cap
    adds r7, r0, #0
    cmp r7, #100
    bhs experience_done
    adds r0, r6, #0
    movs r1, #5
    movs r2, #0
    bl GET_VALUE
    adds r1, r7, #0
    bl EXP_AT_LEVEL
    ldr r1, [sp, #NEW_EXP+20]
    subs r0, r0, r1
    bhi experience_room
    movs r0, #0
experience_room:
    cmp r4, r0
    bls experience_done
    adds r4, r0, #0
experience_done:
    str r4, [sp, #TOTAL_EXP+20]
    adds r0, r4, #0
    ldr r1, [sp, #NEW_EXP+20]
    pop {r4, r5, r6, r7, pc}

// Replaces the call that reads the level when the game checks whether a Rare Candy can be used: at the cap it reads 100.
candy_level:
    push {r4, lr}
    bl GET_VALUE
    adds r4, r0, #0
    ldr r1, =config
    ldrb r1, [r1, #0x10]
    cmp r1, #0
    beq candy_level_done
    bl level_cap
    cmp r4, r0
    blo candy_level_done
    movs r4, #100
candy_level_done:
    adds r0, r4, #0
    pop {r4, pc}

// ---------------------------------------------------------------- shiny Pokemon
// Wild Pokemon. Replaces the call that reads the nature of the new personality (r5; the one looked for is r4): a personality that is not
// shiny counts as having another nature until the tries are over, so nature, gender and ability stay as fair as in the game.
wild_personality:
    push {r6, lr}
    bl NATURE_OF
    adds r6, r0, #0
    cmp r0, r4
    bne wild_personality_done
    ldr r0, =config
    ldrh r0, [r0, #0x0a]
    cmp r0, #1
    bls wild_personality_done
    adds r0, r5, #0
    bl is_shiny
    ldr r1, =config
    ldr r2, [r1, #0x40]
    adds r2, r2, #1
    cmp r0, #0
    bne wild_personality_reset
    ldrh r0, [r1, #0x0a]
    cmp r2, r0
    bhs wild_personality_reset
    str r2, [r1, #0x40]
    movs r6, #0xff
    b wild_personality_done
wild_personality_reset:
    movs r2, #0
    str r2, [r1, #0x40]
wild_personality_done:
    adds r0, r6, #0
    pop {r6, pc}

// Gifts, eggs and the rest. Replaces the second random call: r4 = low half (changed here), returns the high half.
gift_personality:
    push {r5, r6, r7, lr}
    ldr r5, =config
    ldrh r5, [r5, #0x0a]
gift_personality_next:
    bl RANDOM
    adds r6, r0, #0
    cmp r5, #1
    bls gift_personality_done
    lsls r0, r0, #16
    orrs r0, r4
    bl is_shiny
    cmp r0, #0
    bne gift_personality_done
    subs r5, r5, #1
    bl RANDOM
    adds r4, r0, #0
    b gift_personality_next
gift_personality_done:
    adds r0, r6, #0
    pop {r5, r6, r7, pc}

// ---------------------------------------------------------------- persistent items
// Replaces the call that copies the party of the battle (r0) over the saved one (r1), which still has the items of before the battle.
restore_items:
    push {r0, r1, r4, r5, r6, r7, lr}
    sub sp, #12
    movs r4, #0
restore_items_next:
    ldr r0, [sp, #12]
    ldr r1, [r0, #4]
    cmp r4, r1
    bhs restore_items_done
    adds r1, r4, #0
    bl PARTY_MEMBER
    adds r6, r0, #0
    movs r1, #0
    movs r2, #0
    bl GET_VALUE
    str r0, [sp, #4]
    movs r5, #0
restore_items_find:
    ldr r0, [sp, #16]
    ldr r1, [r0, #4]
    cmp r5, r1
    bhs restore_items_skip
    adds r1, r5, #0
    bl PARTY_MEMBER
    adds r7, r0, #0
    movs r1, #0
    movs r2, #0
    bl GET_VALUE
    ldr r1, [sp, #4]
    adds r5, r5, #1
    cmp r0, r1
    bne restore_items_find
    adds r0, r7, #0
    movs r1, #6
    movs r2, #0
    bl GET_VALUE
    cmp r0, #0
    beq restore_items_skip
    str r0, [sp]
    adds r0, r6, #0
    movs r1, #6
    mov r2, sp
    bl SET_VALUE
restore_items_skip:
    adds r4, r4, #1
    b restore_items_next
restore_items_done:
    ldr r0, [sp, #12]
    ldr r1, [sp, #16]
    bl PARTY_COPY
    add sp, #20
    pop {r4, r5, r6, r7, pc}

// ---------------------------------------------------------------- endless objects
// Inside the function that takes an item away, after its «push {r4-r7, lr}; sub sp, #0xc». Replaces «adds r6, r0, #0; adds r7, r1, #0».
keep_item:
    adds r6, r0, #0
    adds r7, r1, #0
    ldr r4, =config
    ldrh r5, [r4, #0x22]
    cmp r5, r7
    beq keep_item_yes
    ldrh r5, [r4, #0x24]
    cmp r5, r7
    beq keep_item_yes
    ldrh r5, [r4, #0x26]
    cmp r5, r7
    beq keep_item_yes
    ldrh r5, [r4, #0x28]
    cmp r5, r7
    beq keep_item_yes
    ldrh r5, [r4, #0x2a]
    cmp r5, r7
    beq keep_item_yes
    bx lr
keep_item_yes:
    movs r0, #1
    add sp, #0xc
    pop {r4, r5, r6, r7, pc}

// Opening the Bag from the menu. Replaces the call that gives the Bag: the objects that are missing are added.
give_items:
    push {r4, r5, r6, lr}
    bl GET_BAG
    adds r4, r0, #0
    ldr r5, =config
    adds r5, #0x22
    movs r6, #5
give_items_next:
    ldrh r1, [r5]
    cmp r1, #0
    beq give_items_skip
    adds r0, r4, #0
    movs r2, #1
    movs r3, #0xb
    bl FIND_ITEM
    cmp r0, #0
    bne give_items_skip
    adds r0, r4, #0
    ldrh r1, [r5]
    movs r2, #1
    movs r3, #0xb
    bl ADD_ITEM
give_items_skip:
    adds r5, #2
    subs r6, r6, #1
    bne give_items_next
    adds r0, r4, #0
    pop {r4, r5, r6, pc}

.pool

// Using an item from the Bag that is not a flute nor a repellent. Replaces «movs r0, #0; pop {r3, r4, r5, pc}»; r4 = screen, r5 = item.
// Going on after the call shows the message in r5.
use_item:
    ldr r1, =config
    ldrh r0, [r1, #0x24]
    cmp r0, r5
    beq use_item_repel
    ldrh r0, [r1, #0x26]
    cmp r0, r5
    beq use_item_cure
    movs r0, #0
    pop {r3, r4, r5, pc}
use_item_repel:
    push {r6, lr}
    adds r0, r4, #0
    bl BAG_ENCOUNTERS
    bl REPEL_STEPS
    ldr r6, =config
    ldrb r1, [r0]
    cmp r1, #0xff
    beq use_item_repel_off
    movs r1, #0xff
    strb r1, [r0]
    ldrh r5, [r6, #0x30]
    b use_item_message
use_item_repel_off:
    movs r1, #0
    strb r1, [r0]
    ldrh r5, [r6, #0x32]
    b use_item_message
use_item_cure:
    push {r6, lr}
    bl SAVE_POINTER
    bl GET_PARTY
    bl HEAL_PARTY
    ldr r6, =config
    ldrh r5, [r6, #0x34]
use_item_message:
    movs r0, #6
    lsls r0, r0, #8
    bl PLAY_EFFECT
    // None is spent.
    ldr r0, =BAG_COUNT
    movs r1, #0
    strh r1, [r4, r0]
    ldr r0, =BAG_TEXTS
    ldr r0, [r4, r0]
    adds r1, r5, #0
    bl NEW_STRING
    adds r5, r0, #0
    pop {r6, pc}

// Every step with a repellent. Replaces «ldrb r1, [r0]; cmp r1, #0»: 255 steps never go down.
repel_step:
    ldrb r1, [r0]
    cmp r1, #0xff
    bne repel_step_done
    movs r1, #0
repel_step_done:
    cmp r1, #0
    bx lr

// ---------------------------------------------------------------- single purchase
// Opening a special shop. Replaces the call that starts the shop (r2 = its list, more arguments in the stack).
shop_special:
    push {r0, r1, r2, r3, r4, r5}
    ldr r3, =SPECIAL_SHOPS
    ldr r5, =NO_ITEM
    movs r1, #0
shop_special_next:
    ldr r0, [r3]
    adds r3, r3, #4
    cmp r0, r2
    beq shop_special_found
shop_special_count:
    ldrh r4, [r0]
    adds r0, r0, #2
    cmp r4, r5
    beq shop_special_next
    adds r1, r1, #1
    b shop_special_count
shop_special_found:
    b shop_open
// The main counter: no special shop is open.
shop_common:
    push {r0, r1, r2, r3, r4, r5}
    movs r2, #0
    movs r1, #0
shop_open:
    ldr r0, =config
    str r2, [r0, #0x60]
    str r1, [r0, #0x64]
    ldr r0, =SHOP_START_THUMB
    mov ip, r0
    pop {r0, r1, r2, r3, r4, r5}
    bx ip

// r0 = shop screen; r0 = flag that remembers the purchase of its item, 0 when it has no limit.
shop_flag:
    push {r4, r5, r6, lr}
    ldr r1, =MART_TYPE
    adds r1, r0, r1
    ldrb r2, [r1]
    cmp r2, #0
    bne shop_flag_none
    ldrb r4, [r1, #1]
    ldrb r2, [r1, #2]
    lsls r2, r2, #8
    orrs r4, r2
    ldr r5, =config
    ldr r6, [r5, #0x60]
    cmp r6, #0
    beq shop_flag_none
    lsrs r1, r4, #3
    cmp r1, #72
    bhs shop_flag_none
    movs r2, #0xa0
    lsls r2, r2, #1
    adds r2, r2, r5
    ldrb r1, [r2, r1]
    movs r2, #7
    ands r2, r4
    lsrs r1, r2
    lsls r1, r1, #31
    bne shop_flag_none
    movs r0, #0
    ldr r3, =NO_ITEM
shop_flag_next:
    ldrh r1, [r6]
    adds r6, r6, #2
    cmp r1, r3
    beq shop_flag_none
    cmp r1, r4
    beq shop_flag_found
    adds r0, r0, #1
    b shop_flag_next
shop_flag_found:
    ldr r1, [r5, #0x64]
    adds r0, r0, r1
    ldr r1, =FIRST_FLAG
    adds r0, r0, r1
    pop {r4, r5, r6, pc}
shop_flag_none:
    movs r0, #0
    pop {r4, r5, r6, pc}

// Choosing a product. Replaces the call that reads its price: no money is enough for one already bought.
shop_price:
    push {r4, r5, r6, lr}
    adds r4, r0, #0
    bl SHOP_PRICE
    adds r5, r0, #0
    adds r0, r4, #0
    bl shop_flag
    adds r6, r0, #0
    beq shop_price_done
    bl SAVE_POINTER
    bl GET_FLAGS
    adds r1, r6, #0
    bl CHECK_FLAG
    cmp r0, #0
    beq shop_price_done
    movs r5, #0
    subs r5, r5, #1
shop_price_done:
    adds r0, r5, #0
    pop {r4, r5, r6, pc}

// The most that can be bought at once. Replaces «ldrh r0, [r5, r1]; cmp r0, #99»; r5 = shop screen.
shop_amount:
    push {r1, r4, lr}
    ldrh r4, [r5, r1]
    adds r0, r5, #0
    bl shop_flag
    cmp r0, #0
    beq shop_amount_done
    movs r4, #1
    ldr r1, [sp]
    strh r4, [r5, r1]
shop_amount_done:
    adds r0, r4, #0
    pop {r1, r4}
    pop {r2}
    mov lr, r2
    cmp r0, #99
    bx lr

// The purchase itself. Replaces the call that puts the item in the Bag; r4 = shop screen.
shop_buy:
    push {r5, lr}
    bl ADD_ITEM
    adds r5, r0, #0
    adds r0, r4, #0
    bl shop_flag
    cmp r0, #0
    beq shop_buy_done
    push {r0}
    bl SAVE_POINTER
    bl GET_FLAGS
    pop {r1}
    bl SET_FLAG
shop_buy_done:
    adds r0, r5, #0
    pop {r5, pc}

// ---------------------------------------------------------------- several teams
// r0 = trainer; r0 = first file of its other teams, r1 = how many (0 = none).
team_row:
    ldr r2, =config
    movs r3, #0xc8
    lsls r3, r3, #1
    adds r2, r2, r3
team_row_next:
    ldrh r3, [r2]
    cmp r3, #0
    beq team_row_none
    cmp r3, r0
    beq team_row_found
    adds r2, r2, #4
    b team_row_next
team_row_found:
    ldrh r0, [r2, #2]
    lsrs r1, r0, #14
    lsls r0, r0, #18
    lsrs r0, r0, #18
    bx lr
team_row_none:
    movs r1, #0
    bx lr

// A battle begins. Replaces the call that reads the trainer r0 into r1: one of its teams, all with the same chance.
team_choose:
    push {r4, r5, r6, lr}
    adds r4, r0, #0
    adds r5, r1, #0
    bl team_row
    cmp r1, #0
    beq team_choose_done
    push {r0, r1}
    bl RANDOM
    pop {r2, r3}
    adds r3, r3, #1
    muls r0, r3, r0
    lsrs r0, r0, #16
    beq team_choose_first
    adds r0, r0, r2
    subs r0, r0, #1
    b team_choose_keep
team_choose_first:
    adds r0, r4, #0
team_choose_keep:
    ldr r1, =config
    adds r1, r1, #0x68
    strh r4, [r1]
    strh r0, [r1, #2]
    adds r4, r0, #0
team_choose_done:
    adds r0, r4, #0
    adds r1, r5, #0
    bl TRAINER_DATA
    pop {r4, r5, r6, pc}

// r0 = trainer; r0 = file of the team it brought to this battle. Keeps r1.
team_file:
    ldr r2, =config
    adds r2, r2, #0x68
    ldrh r3, [r2]
    cmp r3, r0
    bne team_file_done
    cmp r3, #0
    beq team_file_done
    ldrh r0, [r2, #2]
team_file_done:
    bx lr

// The same two calls when the battle builds the team, and when it counts the money of the prize.
team_build:
team_prize:
    push {r4, lr}
    bl team_file
    bl TRAINER_TEAM
    pop {r4, pc}

team_prize_data:
    push {r4, lr}
    bl team_file
    bl TRAINER_DATA
    pop {r4, pc}

// The use of the two items that open a script (see NdsMenuScript.cs), chosen in the Bag and with the button: like the Azure Flute.
// The game passes the number of the item to the script.
script_menu:
    ldr r2, =MENU_SCRIPT
    ldr r3, =SCRIPT_FROM_MENU
    bx r3

script_field:
    push {r4, lr}
.if SCRIPT_TASK
    // This game has no function for it: the data of the script and the task that starts it.
    sub sp, #8
    adds r4, r0, #0
    ldrh r1, [r4, #0x24]
    movs r2, #0
    str r2, [sp]
    adds r3, r2, #0
    ldr r0, =MENU_SCRIPT
    bl SCRIPT_IN_FIELD
    adds r2, r0, #0
    ldr r1, =SCRIPT_TASK
    ldr r0, [r4]
    bl CREATE_TASK
    movs r0, #0
    add sp, #8
.else
    ldr r1, =MENU_SCRIPT
    bl SCRIPT_IN_FIELD
    movs r0, #0
.endif
    pop {r4, pc}

// Command of the scripts that a mint uses, in the place of one that did nothing: Pokemon of the party, nature and variable for the result (1 = changed).
// The mark after the command tells it from any other use of the old one. The nature comes from the personality, so another one is looked for with the
// same gender, ability and shine: the same change in both halves, and the three bits that shine does not look at. An Unown keeps its letter too:
// for a few of them (1 in 2000) some nature cannot be reached, and the result is 0 as well.
nature_command:
    ldr r1, [r0, #8]
    ldrb r2, [r1]
    ldrb r3, [r1, #1]
    lsls r3, r3, #8
    orrs r2, r3
    ldr r3, =NATURE_MARK
    cmp r2, r3
    beq nature_command_ours
    movs r0, #0
    bx lr
nature_command_ours:
    push {r4, r5, r6, r7, lr}
    sub sp, #12
    adds r1, r1, #2
    str r1, [r0, #8]
    adds r4, r0, #0
    adds r7, r0, #0
    adds r7, #0x80
    ldr r7, [r7]
    bl READ_WORD
    adds r1, r0, #0
    adds r0, r7, #0
    bl GET_VARIABLE
    adds r5, r0, #0
    adds r0, r4, #0
    bl READ_WORD
    adds r1, r0, #0
    adds r0, r7, #0
    bl GET_VARIABLE
    adds r6, r0, #0
    adds r0, r4, #0
    bl READ_WORD
    adds r1, r0, #0
    adds r0, r7, #0
    bl VARIABLE_POINTER
    str r0, [sp]
    bl SAVE_POINTER
    bl GET_PARTY
    adds r1, r5, #0
    bl PARTY_MEMBER
    adds r5, r0, #0
    movs r1, #0
    movs r2, #0
    bl GET_VALUE
    adds r4, r0, #0
    bl NATURE_OF
    cmp r0, r6
    beq nature_command_same
    adds r0, r5, #0
    movs r1, #5
    movs r2, #0
    bl GET_VALUE
    str r0, [sp, #4]
    movs r7, #0
nature_command_next:
    ldr r0, [sp, #4]
    cmp r0, #201
    beq nature_command_unown
    lsrs r1, r7, #3
    lsls r1, r1, #8
    movs r2, #7
    ands r2, r7
    lsls r2, r2, #16
    b nature_command_try
nature_command_unown:
    // Six bits at 2, six at 10, and the bit 2 of the high half alone.
    movs r1, #0x3f
    ands r1, r7
    lsls r1, r1, #2
    lsls r2, r7, #20
    lsrs r2, r2, #26
    lsls r2, r2, #10
    orrs r1, r2
    lsrs r2, r7, #12
    lsls r2, r2, #18
nature_command_try:
    lsls r0, r1, #16
    orrs r0, r1
    eors r0, r2
    eors r0, r4
    str r0, [sp, #8]
    bl NATURE_OF
    cmp r0, r6
    beq nature_command_found
    adds r7, r7, #1
    lsrs r0, r7, #13
    beq nature_command_next
nature_command_same:
    movs r0, #0
    b nature_command_done
nature_command_found:
    adds r0, r5, #0
    ldr r1, [sp, #8]
    bl SET_PERSONALITY
    adds r0, r5, #0
    bl LEVEL_AND_STATS
    movs r0, #1
nature_command_done:
    ldr r1, [sp]
    strh r0, [r1]
    movs r0, #0
    add sp, #12
    pop {r4, r5, r6, r7, pc}

.pool

// Several candies in a row while R is held, on the screen of the party after a candy. Replaces «adds r4, r0, #0; ldrb r0, [r4, r1]»: r0 = screen,
// r1 = where its state is; returns the state (7 = wait) in r0 and keeps r1. The windows of the statistics are skipped, the moves are still learned
// and the evolution is looked for after the last one, when no candy is left, the level is the highest or R is not held.
candy_more:
    push {r1, r5, r6, lr}
    adds r4, r0, #0
    ldrb r6, [r4, r1]
    ldr r0, =KEYS
    ldr r0, [r0, #0x44]
    lsls r0, r0, #23
    bpl candy_more_done
    cmp r6, #0
    beq candy_more_grown
    cmp r6, #6
    bne candy_more_done
    ldr r5, =PARTY_SCREEN
    ldr r5, [r4, r5]
    sub sp, #4
    movs r0, #12
    str r0, [sp]
    ldr r0, [r5]
    ldr r1, =USED_ITEM
    ldrh r1, [r5, r1]
    ldr r2, =PARTY_SLOT
    ldrb r2, [r4, r2]
    movs r3, #0
    bl CAN_USE_ITEM
    add sp, #4
    cmp r0, #1
    bne candy_more_done
    ldr r0, [r5, #4]
    ldr r1, =USED_ITEM
    ldrh r1, [r5, r1]
    movs r2, #1
    movs r3, #12
    bl TAKE_ITEM
    cmp r0, #0
    beq candy_more_done
    adds r0, r4, #0
    bl USE_CANDY
    ldr r0, =config
    adds r0, #0x44
    movs r1, #0
    strh r1, [r0]
    b candy_more_wait
candy_more_grown:
    subs r1, r1, #3
    ldrb r0, [r4, r1]
    bl PRINTER_ACTIVE
    cmp r0, #0
    bne candy_more_done
    ldr r2, =config
    adds r2, #0x44
    ldrh r0, [r2]
    adds r0, r0, #1
    strh r0, [r2]
    cmp r0, #10
    blo candy_more_wait
    movs r0, #0
    strh r0, [r2]
    ldr r5, =PARTY_SCREEN
    ldr r5, [r4, r5]
    ldr r1, =USED_ITEM
    adds r1, #0x10
    str r0, [r5, r1]
    ldr r1, [sp]
    movs r0, #3
    strb r0, [r4, r1]
candy_more_wait:
    movs r6, #7
candy_more_done:
    adds r0, r6, #0
    pop {r1, r5, r6, pc}

.pool
