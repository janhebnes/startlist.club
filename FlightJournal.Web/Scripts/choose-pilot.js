/*
 * Choosing the pilot of a user: Views/UsersAdmin/_PilotChoice.cshtml, on the pages Create and Edit.
 * Names come from the clubs' own data, so they are inserted as text only.
 */
(function ($) {
    "use strict";

    $(function () {
        var box = $("#pilot-choice");
        if (!box.length) {
            return;
        }

        var form = box.closest("form"),
            token = form.find("input[name=__RequestVerificationToken]").val(),
            search = $("#PilotSearch"),
            id = $("#PilotId"),
            address = $("#Email"),
            accounts = $("#pilot-accounts"),
            linkedId = box.attr("data-linked-id"),
            linkedClub = box.attr("data-linked-club"),
            whenEmpty = linkedId,   // an empty search keeps the link, until it is removed on purpose
            chosen = id.val() === "" ? null : { club: box.attr("data-chosen-club"), email: box.attr("data-chosen-email") },
            linked = id.val() === linkedId ? chosen : null,
            filled = box.attr("data-chosen-email"),
            more = false,
            searches = 0;

        function clean(email) {
            return (email || "").replace(/ /g, "").toLowerCase();
        }

        function hasText() {
            return $.trim(search.val()) !== "";
        }

        function hasClubRole() {
            return form.find("input[name=SelectedRole]").filter("[value=Manager],[value=Editor]").is(":checked");
        }

        function refresh() {
            var none = id.val() === "",
                removed = none && linkedId !== "" && !hasText(),
                moves = chosen && linkedClub && id.val() !== linkedId && chosen.club !== linkedClub && hasClubRole();

            $("#pilot-removed").toggle(removed);
            $("#pilot-needed").toggle(none && !removed && hasClubRole());
            $("#pilot-other-address").toggle(!!chosen && chosen.email !== undefined && clean(address.val()) !== "" && clean(address.val()) !== clean(chosen.email));
            $("#pilot-moves").toggle(!!moves).text(moves ? movesText(linkedClub, chosen.club) : "");
        }

        function movesText(from, to) {
            return $("#pilot-moves").attr("data-text").replace(/\{(0|1)\}/g, function (match, number) {
                return number === "0" ? from : to;
            });
        }

        function hideMessages() {
            $("#pilot-none, #pilot-more, #pilot-unclear, #pilot-gone").hide();
            accounts.hide();
        }

        function showAccounts(list) {
            var items = accounts.find("ul").empty();
            $.each(list, function (i, account) {
                var item = $("<li>").appendTo(items);
                $("<a>", { target: "_blank", rel: "noopener", href: box.attr("data-account-page").replace("_account_", encodeURIComponent(account.id)) })
                    .text(account.userName).appendTo(item);
                if (account.signsInBySms) {
                    $("<span>").text(" (" + accounts.attr("data-sms") + ")").appendTo(item);
                }
            });
            accounts.toggle(list.length > 0);
        }

        function choose(pilot) {
            hideMessages();
            id.val(pilot.id);
            chosen = { club: pilot.club };
            refresh();

            $.post(box.attr("data-details"), { pilotId: pilot.id, __RequestVerificationToken: token }, null, "json")
                .done(function (details) {
                    if (id.val() !== String(details.id)) {
                        return; // another one was chosen meanwhile
                    }
                    chosen = { club: details.club, email: details.email || "" };
                    // An address the administrator has typed is never replaced
                    if (box.attr("data-fills-address") === "true" && (clean(address.val()) === "" || clean(address.val()) === clean(filled))) {
                        filled = chosen.email;
                        address.val(filled);
                    }
                    showAccounts($.grep(details.accounts, function (account) { return account.id !== $("#Id").val(); }));
                    refresh();
                })
                .fail(function (response) {
                    if (response.status === 404 && id.val() === String(pilot.id)) {
                        id.val("");
                        chosen = null;
                        refresh();
                        $("#pilot-gone").show();
                    }
                });
        }

        search.autocomplete({
            minLength: 2,
            delay: 300,
            source: function (request, respond) {
                var number = ++searches;
                $.post(box.attr("data-find"), { term: request.term, __RequestVerificationToken: token }, null, "json")
                    .done(function (result) {
                        if (number === searches) {
                            more = result.more;
                        }
                        respond($.map(result.pilots, function (pilot) {
                            var text = pilot.name + ", " + pilot.club;
                            return { label: text, value: text, pilot: pilot };
                        }));
                    })
                    .fail(function () {
                        respond(null);
                    });
            },
            response: function (event, ui) {
                $("#pilot-none").toggle(!!ui.content && ui.content.length === 0);
                $("#pilot-more").toggle(!!ui.content && more);
            },
            // The arrow keys only move in the list. The text is filled in when a pilot is chosen
            focus: function () {
                return false;
            },
            select: function (event, ui) {
                choose(ui.item.pilot);
            }
        });

        search.on("input", function () {
            hideMessages();
            id.val(hasText() ? "" : whenEmpty);
            chosen = id.val() === "" ? null : linked;
            refresh();
        });

        // Enter chooses from the list, and never sends the form from here
        search.on("keydown", function (event) {
            if (event.which === 13) {
                event.preventDefault();
            }
        });

        $("#pilot-remove").on("click", function () {
            hideMessages();
            whenEmpty = "";
            id.val("");
            search.val("");
            chosen = null;
            $(this).prop("disabled", true);
            refresh();
        });

        address.on("input", refresh);
        form.on("change", "input[name=SelectedRole]", refresh);

        // The server refuses it too, but then the password must be typed again
        form.on("submit", function (event) {
            if (hasText() && id.val() === "") {
                event.preventDefault();
                $("#pilot-unclear").show();
                search.focus();
            }
        });

        refresh();
    });
})(jQuery);
