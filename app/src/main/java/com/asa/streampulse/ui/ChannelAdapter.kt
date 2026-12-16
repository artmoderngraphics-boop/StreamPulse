package com.asa.streampulse.ui

import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ImageView
import android.widget.TextView
import androidx.recyclerview.widget.RecyclerView
import coil.load
import com.asa.streampulse.R
import com.asa.streampulse.model.ChannelItem

class ChannelAdapter(
    private val onPlayMain: (ChannelItem) -> Unit,
    private val onPlayMini: (ChannelItem) -> Unit,
    private val onToggleFav: (ChannelItem) -> Unit
) : RecyclerView.Adapter<ChannelAdapter.VH>() {

    private val items = mutableListOf<ChannelItem>()

    fun submitList(newItems: List<ChannelItem>) {
        items.clear()
        items.addAll(newItems)
        notifyDataSetChanged()
    }

    override fun onCreateViewHolder(parent: ViewGroup, viewType: Int): VH {
        val v = LayoutInflater.from(parent.context).inflate(R.layout.item_channel, parent, false)
        return VH(v)
    }

    override fun getItemCount(): Int = items.size

    override fun onBindViewHolder(holder: VH, position: Int) {
        val item = items[position]
        holder.nameText.text = item.name
        holder.groupText.text = item.group
        holder.initialsText.text = item.initials
        holder.favBtn.text = if (item.isFavorite) "★" else "☆"

        if (item.logoUrl.isNotBlank()) {
            holder.logoImage.visibility = View.VISIBLE
            holder.logoImage.load(item.logoUrl) {
                crossfade(true)
                listener(
                    onError = { _, _ -> holder.logoImage.visibility = View.GONE }
                )
            }
        } else {
            holder.logoImage.visibility = View.GONE
        }

        // Clicking row itself (Phone tap OR Android TV Remote OK button!) plays on Main Screen
        holder.itemView.setOnClickListener { onPlayMain(item) }
        // Long-pressing row on Android TV Remote opens directly in Floating Mini TV (PiP)!
        holder.itemView.setOnLongClickListener {
            onPlayMini(item)
            true
        }

        holder.miniBtn.setOnClickListener { onPlayMini(item) }
        holder.favBtn.setOnClickListener { onToggleFav(item) }
    }

    class VH(view: View) : RecyclerView.ViewHolder(view) {
        val initialsText: TextView = view.findViewById(R.id.chInitialsText)
        val logoImage: ImageView = view.findViewById(R.id.chLogoImage)
        val nameText: TextView = view.findViewById(R.id.chNameText)
        val groupText: TextView = view.findViewById(R.id.chGroupText)
        val miniBtn: TextView = view.findViewById(R.id.chMiniBtn)
        val favBtn: TextView = view.findViewById(R.id.chFavBtn)
    }
}
