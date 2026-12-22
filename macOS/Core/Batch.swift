import Foundation

extension [SessionTag] {
    // An open editor works on its own copy of the tags. Bring in what changed elsewhere
    // and keep the edits that are not saved yet.
    func merging(from old: [SessionTag], to new: [SessionTag], adding: Bool) -> [SessionTag] {
        let before = Dictionary(uniqueKeysWithValues:old.map { ($0.id,$0) })
        let after = Dictionary(uniqueKeysWithValues:new.map { ($0.id,$0) })
        let kept = compactMap { tag -> SessionTag? in
            guard let prior = before[tag.id] else { return tag }
            guard let current = after[tag.id] else { return nil }
            return current == prior ? tag : current
        }
        guard adding else { return kept }
        return kept + new.filter { tag in before[tag.id] == nil && !kept.contains { $0.id == tag.id } }
    }
}

struct SessionPatch {
    enum Field: String, CaseIterable { case keep = "Не менять", replace = "Заменить", append = "Дополнить", clear = "Очистить" }
    enum Tags: String, CaseIterable { case keep = "Не менять", add = "Добавить", remove = "Убрать", replace = "Заменить все" }
    var project: SessionTag?
    var clearProject = false
    var tagAction = Tags.keep
    var tags: [SessionTag] = []
    var titleAction = Field.keep
    var notesAction = Field.keep
    var title = ""
    var notes = ""

    func apply(_ original: Session) -> Session {
        var row = original
        var assigned = row.tags ?? []
        if clearProject, !assigned.isEmpty { assigned.removeFirst() }
        switch tagAction {
        case .keep: break
        case .add:
            for tag in tags where !assigned.contains(where:{ $0.id == tag.id }) { assigned.append(tag) }
        case .remove: assigned.removeAll { current in tags.contains { $0.id == current.id } }
        case .replace: assigned = tags
        }
        if let project {
            assigned.removeAll { $0.id == project.id }
            assigned.insert(project,at:0)
        }
        row.tags = assigned.isEmpty ? nil : assigned
        func text(_ action:Field, _ old:String?, _ value:String, _ separator:String) -> String? {
            switch action {
            case .keep: return old
            case .clear: return nil
            case .append: return [old,value].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator:separator)
            case .replace: return value.isEmpty ? nil : value
            }
        }
        row.title = text(titleAction,row.title,title," ")
        row.notes = text(notesAction,row.notes,notes,"\n")
        return row
    }
}

struct RowSelection {
    var ids = Set<String>()
    private var anchor: String?
    mutating func select(_ id:String, in rows:[String], range:Bool, additive:Bool) {
        guard let index = rows.firstIndex(of:id) else { return }
        if range, let anchor, let start = rows.firstIndex(of:anchor) {
            let span = Set(rows[min(index,start)...max(index,start)])
            ids = additive ? ids.union(span) : span
        } else {
            if !ids.insert(id).inserted { ids.remove(id) }
            anchor = id
        }
    }
}
